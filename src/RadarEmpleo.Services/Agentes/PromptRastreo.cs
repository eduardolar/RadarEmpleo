using System.Globalization;
using System.Text;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Rastreos;

namespace RadarEmpleo.Services.Agentes;

/// <summary>Una oferta que ya está en la app (candidatura u oferta de un rastreo): el Rastreo no la vuelve a proponer.</summary>
public sealed record OfertaYaVista(string Empresa, string Puesto, string? Enlace);

/// <summary>Lo que va al prompt de Rastreo. Todo lo calcula la app: nada sale del cuerpo de una petición.</summary>
/// <param name="Perfil">El texto de <c>perfil-busqueda.md</c>.</param>
/// <param name="YaVistas">Las más recientes primero: si no caben todas, se quedan fuera las más antiguas.</param>
/// <param name="Desde">Se busca lo publicado desde este día (de Madrid).</param>
/// <param name="Hoy">El día de Madrid en que se lanza.</param>
/// <param name="NombreInforme">El <c>rastreo_AAAA-MM-DD(_N).md</c> que da la app (<see cref="NombreInformeRastreo.Siguiente"/>).</param>
public sealed record DatosRastreo(
    string Perfil,
    IReadOnlyList<OfertaYaVista> YaVistas,
    DateOnly Desde,
    DateOnly Hoy,
    string NombreInforme);

/// <summary>
/// Monta el prompt de Rastreo con su plantilla embebida y <see cref="PlantillaPrompt.RellenarPorSecciones"/>: los datos del
/// rastreo, el perfil y las ofertas ya vistas van cada uno en su bloque, con una clave distinta por bloque y por rastreo.
/// Salvo por esas claves, es pura.
/// </summary>
public static class PromptRastreo
{
    /// <summary>Largo máximo del perfil de búsqueda en el prompt, el mismo que en AnalizarEncaje.</summary>
    public const int LargoPerfil = PromptAnalizarEncaje.LargoPerfil;

    /// <summary>Largo máximo de la lista de ofertas ya vistas en el prompt, con sus saltos de línea.</summary>
    public const int LargoVistas = 15_000;

    /// <summary>Largo máximo del enlace de una oferta ya vista: uno más largo no entra (<see cref="PlantillaPrompt.SinEnlace"/>).</summary>
    public const int LargoEnlace = 2000;

    /// <summary>
    /// Lo que dice la plantilla (<c>prompts/rastreo.md</c>): como mucho, estas búsquedas, páginas abiertas y ofertas. El de
    /// ofertas es también el tope del esquema y de <see cref="Contratos.ResultadoRastreo"/>.
    /// </summary>
    public const int MaximoBusquedas = 10;
    public const int MaximoPaginas = 30;
    public const int MaximoOfertas = 15;

    public const string SinVistas = "(ninguna)";
    public const string LecturaSinVistas = "todavía no hay ninguna";

    private const string Separador = " — ";

    /// <param name="nuevaClave">De dónde salen las claves de los bloques; por defecto, al azar (los tests ponen las suyas).</param>
    /// <exception cref="ArgumentException">El nombre del informe no es de los de la app.</exception>
    public static string Montar(DatosRastreo datos, Func<string>? nuevaClave = null)
    {
        if (!NombreInformeRastreo.EsValido(datos.NombreInforme))
            throw new ArgumentException("El nombre del informe de rastreo no es válido.", nameof(datos));

        // Como en AnalizarEncaje: se mide lo que de verdad entraría, para avisar justo cuando la plantilla recorta.
        var perfil = PlantillaPrompt.Normalizar(datos.Perfil, unaLinea: false, neutralizar: false);
        var (vistas, cuantas) = Vistas(datos.YaVistas);

        return PlantillaPrompt.RellenarPorSecciones(Prompts.Plantilla(DefinicionesTareas.Rastreo), new Dictionary<string, DatoPrompt>
        {
            ["hoy"] = new(Fecha(datos.Hoy), 10),
            ["desde"] = new(Fecha(datos.Desde), 10),
            ["informe"] = new(datos.NombreInforme, 100),
            ["lecturaPerfil"] = new(perfil.Length > LargoPerfil ? PromptAnalizarEncaje.PerfilRecortado : PromptAnalizarEncaje.PerfilEntero, 200),
            ["perfil"] = new(perfil, LargoPerfil, UnaLinea: false),
            ["lecturaVistas"] = new(LecturaVistas(cuantas, datos.YaVistas.Count), 200),
            ["vistas"] = new(cuantas == 0 ? SinVistas : vistas, LargoVistas, UnaLinea: false)
        }, nuevaClave);
    }

    /// <summary>Lo que dice el título del bloque de las ya vistas: cuántas van y, si no caben todas, de cuántas.</summary>
    public static string LecturaVistas(int cuantas, int total) =>
        total == 0 ? LecturaSinVistas
        : cuantas == total ? $"las {total}, las más recientes primero"
        : $"solo las {cuantas} más recientes de {total}: no caben todas";

    /// <summary>
    /// Una línea por oferta, «Empresa — Puesto — enlace», en el orden dado y hasta <see cref="LargoVistas"/>: la primera que
    /// no cabe entera y las que van detrás se quedan fuera (nunca media línea). Cada campo va en una línea y limpio, tal
    /// como entra en el prompt, así que una oferta no puede fingir que es dos ni cerrar el bloque.
    /// </summary>
    private static (string Texto, int Cuantas) Vistas(IReadOnlyList<OfertaYaVista> ofertas)
    {
        var texto = new StringBuilder();
        var cuantas = 0;
        foreach (var oferta in ofertas)
        {
            var linea = string.Join(Separador, Campo(oferta.Empresa, 200), Campo(oferta.Puesto, 300), EnlaceEnUnaLinea(oferta.Enlace));
            var conSalto = cuantas == 0 ? linea.Length : linea.Length + 1;
            if (texto.Length + conSalto > LargoVistas) break;
            if (cuantas > 0) texto.Append('\n');
            texto.Append(linea);
            cuantas++;
        }
        return (texto.ToString(), cuantas);
    }

    /// <summary>
    /// El enlace de una ya vista, o <see cref="PlantillaPrompt.SinEnlace"/> si no es una dirección web, si lleva dentro
    /// espacios en blanco o saltos de cualquier tipo (<c>Uri</c> los acepta, y detrás podría ir texto que parezca una orden
    /// u otra línea) o si pasa de <see cref="LargoEnlace"/>: no se recorta, porque media dirección es otra dirección.
    /// </summary>
    private static string EnlaceEnUnaLinea(string? enlace)
    {
        var limpio = enlace?.Trim() ?? "";
        if (limpio.Length > LargoEnlace || limpio.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) return PlantillaPrompt.SinEnlace;
        var seguro = PlantillaPrompt.EnlaceSeguro(limpio);
        return seguro.Length > LargoEnlace ? PlantillaPrompt.SinEnlace : Campo(seguro, LargoEnlace);
    }

    /// <summary>Un campo en una línea, limpio y recortado, tal como entra en el prompt; vacío, «(sin dato)».</summary>
    internal static string Campo(string? valor, int largo)
    {
        var limpio = Textos.Recortar(PlantillaPrompt.Normalizar(valor, unaLinea: true, neutralizar: false), largo).Trim();
        return limpio.Length == 0 ? "(sin dato)" : limpio;
    }

    private static string Fecha(DateOnly dia) => dia.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
