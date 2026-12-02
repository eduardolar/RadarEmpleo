using System.Text;
using System.Text.RegularExpressions;

namespace RadarEmpleo.Services.Agentes;

/// <summary>Un tramo de texto de un .docx tal como va al prompt de Redactar.</summary>
/// <param name="Id">El identificador que le da la app (<c>p12.t2</c>): <see cref="PromptRedactar.EsIdTramo"/>.</param>
/// <param name="Fijo">No se puede cambiar (fechas, niveles de idioma, correo, teléfono, direcciones): se enseña marcado.</param>
public sealed record TramoRedactar(string Id, string Texto, bool Fijo = false);

/// <summary>Un fallo que hay que corregir: de las reglas de la app o del revisor. También es un dato, no una orden.</summary>
/// <param name="Documento">«CV» o «Carta».</param>
/// <param name="Tramo">El tramo del fallo, si se sabe.</param>
/// <param name="Cita">El texto exacto del documento, si lo hay.</param>
public sealed record FalloRedactar(string Documento, string? Tramo, string? Cita, string Problema, string? Arreglo);

/// <summary>Lo que va al prompt de Redactar. Todo lo da la app: nada sale del cuerpo de una petición.</summary>
/// <param name="Modalidad">Ya en texto («Híbrido (2 días en Madrid)»).</param>
/// <param name="TextoOferta">El texto descargado por la app, o null si no se ha podido leer.</param>
/// <param name="Encaje">El del análisis de encaje, ya en texto («Medio»).</param>
/// <param name="Cv">Los tramos del CV de partida (o de la vuelta anterior, si es una corrección), en el orden del documento.</param>
/// <param name="Carta">Los de la carta, o null si no se pide carta.</param>
/// <param name="Fallos">Lo que hay que corregir; null o vacía en la primera redacción.</param>
/// <param name="OfertaRecortada">La descarga solo trajo el principio de la página.</param>
/// <param name="ConCorreo">Se pide también el correo de envío (F8b).</param>
public sealed record DatosRedactar(
    string Empresa,
    string Puesto,
    string? Enlace,
    string? Ubicacion,
    string? Modalidad,
    string? TextoOferta,
    string? Encaje,
    string? Pega,
    string? Analisis,
    string Perfil,
    IReadOnlyList<TramoRedactar> Cv,
    IReadOnlyList<TramoRedactar>? Carta = null,
    IReadOnlyList<FalloRedactar>? Fallos = null,
    bool OfertaRecortada = false,
    bool ConCorreo = false);

/// <summary>
/// Monta el prompt de Redactar con su plantilla embebida y <see cref="PlantillaPrompt.RellenarPorSecciones"/>: la ficha, la
/// oferta, el análisis de encaje, el perfil, los tramos del CV, los de la carta y los fallos van cada uno en su bloque, con
/// una clave distinta por bloque y por redacción. Salvo por esas claves, es pura.
/// </summary>
public static partial class PromptRedactar
{
    /// <summary>Largo máximo del texto de la oferta y del perfil en el prompt, los mismos que en AnalizarEncaje.</summary>
    public const int LargoOferta = PromptAnalizarEncaje.LargoOferta;
    public const int LargoPerfil = PromptAnalizarEncaje.LargoPerfil;

    /// <summary>Largo máximo de la pega y del análisis de encaje: los de su esquema.</summary>
    public const int LargoPega = 2000;
    public const int LargoAnalisis = 8000;

    /// <summary>Largo máximo del texto de un tramo y de todos los tramos de un documento, con sus saltos de línea.</summary>
    public const int LargoTramo = 2000;
    public const int LargoDocumento = 20_000;

    /// <summary>Largo máximo del identificador de un tramo, el mismo que en el esquema.</summary>
    public const int LargoIdTramo = 40;

    /// <summary>Largo máximo de la lista de fallos y de cada uno de sus campos (los del esquema de Revisar).</summary>
    public const int LargoFallos = 15_000;
    public const int LargoCampoFallo = 300;

    /// <summary>Cómo es el identificador de un tramo; es también el patrón del esquema (<c>prompts/redactar.schema.json</c>).</summary>
    public const string PatronIdTramo = @"^[a-z0-9]+(\.[a-z0-9]+)*$";

    public const string MarcaFijo = "FIJO";
    public const string OfertaSinLeer = "no se ha podido leer: trabaja con la ficha y el análisis y dilo en las dudas";
    public const string SinAnalisis = "(sin análisis)";
    public const string SinCarta = "(sin carta)";
    public const string LecturaSinCarta = "no se pide carta: `carta` es null";
    public const string SinFallos = "(ninguno)";
    public const string LecturaSinFallos = "ninguno: es la primera redacción";

    /// <param name="nuevaClave">De dónde salen las claves de los bloques; por defecto, al azar (los tests ponen las suyas).</param>
    /// <exception cref="ArgumentException">El CV no trae tramos, la carta viene sin ninguno o hay un identificador de tramo
    /// que no vale o repetido (errores de código: los tramos los numera la app).</exception>
    public static string Montar(DatosRedactar datos, Func<string>? nuevaClave = null)
    {
        if (datos.Cv.Count == 0) throw new ArgumentException("El CV no trae tramos.", nameof(datos));
        if (datos.Carta is { Count: 0 }) throw new ArgumentException("La carta no trae tramos: si no se pide, va null.", nameof(datos));

        // Como en AnalizarEncaje: se mide lo que de verdad entraría, para avisar justo cuando la plantilla recorta.
        var oferta = PlantillaPrompt.Normalizar(datos.TextoOferta, unaLinea: false, neutralizar: false);
        var perfil = PlantillaPrompt.Normalizar(datos.Perfil, unaLinea: false, neutralizar: false);
        var analisis = PlantillaPrompt.Normalizar(datos.Analisis, unaLinea: false, neutralizar: false);
        var leida = oferta.Length > 0;
        var lecturaOferta = !leida ? OfertaSinLeer
            : datos.OfertaRecortada || oferta.Length > LargoOferta ? PromptAnalizarEncaje.OfertaRecortada
            : PromptAnalizarEncaje.OfertaEntera;
        var (cv, lecturaCv) = Tramos(datos.Cv);
        var (carta, lecturaCarta) = datos.Carta is null ? (SinCarta, LecturaSinCarta) : Tramos(datos.Carta);
        var (fallos, cuantosFallos) = Lineas((datos.Fallos ?? []).Select(Fallo), LargoFallos);
        var totalFallos = datos.Fallos?.Count ?? 0;

        return PlantillaPrompt.RellenarPorSecciones(Prompts.Plantilla(DefinicionesTareas.Redactar), new Dictionary<string, DatoPrompt>
        {
            ["empresa"] = new(datos.Empresa, 200),
            ["puesto"] = new(datos.Puesto, 300),
            ["enlace"] = new(PlantillaPrompt.EnlaceSeguro(datos.Enlace), 2000),
            ["ubicacion"] = new(datos.Ubicacion, 200),
            ["modalidad"] = new(datos.Modalidad, 400),
            ["conCorreo"] = new(datos.ConCorreo ? "sí" : "no", 2),
            ["lecturaOferta"] = new(lecturaOferta, 200),
            ["oferta"] = new(leida ? oferta : "(sin texto)", LargoOferta, UnaLinea: false),
            ["encaje"] = new(datos.Encaje, 50),
            ["pega"] = new(datos.Pega, LargoPega),
            ["analisis"] = new(analisis.Length > 0 ? analisis : SinAnalisis, LargoAnalisis, UnaLinea: false),
            ["lecturaPerfil"] = new(perfil.Length > LargoPerfil ? PromptAnalizarEncaje.PerfilRecortado : PromptAnalizarEncaje.PerfilEntero, 200),
            ["perfil"] = new(perfil, LargoPerfil, UnaLinea: false),
            ["lecturaCv"] = new(lecturaCv, 200),
            ["cv"] = new(cv, LargoDocumento, UnaLinea: false),
            ["lecturaCarta"] = new(lecturaCarta, 200),
            ["carta"] = new(carta, LargoDocumento, UnaLinea: false),
            ["lecturaFallos"] = new(LecturaFallos(cuantosFallos, totalFallos), 200),
            ["fallos"] = new(cuantosFallos == 0 ? SinFallos : fallos, LargoFallos, UnaLinea: false)
        }, nuevaClave);
    }

    /// <summary>¿Vale como identificador de un tramo? Letras minúsculas y cifras separadas por puntos, hasta <see cref="LargoIdTramo"/>.</summary>
    public static bool EsIdTramo(string? id) =>
        // En .NET «$» también vale antes de un salto de línea final: la coincidencia tiene que ser el texto entero.
        id is { Length: > 0 and <= LargoIdTramo } && IdTramo().Match(id).Length == id.Length;

    /// <summary>
    /// Los tramos de un documento, uno por línea y en su orden: «[p12.t2] texto» los que se ofrecen para cambiar y
    /// «[p3.t1 FIJO] texto» los fijos. El texto va en una línea y limpio, así que un tramo no puede fingir que es dos ni
    /// cerrar el bloque, y la marca de fijo va dentro de los corchetes, que solo escribe la app. Hasta
    /// <see cref="LargoDocumento"/>: el primero que no cabe entero y los que van detrás se quedan fuera, y el título lo dice.
    /// También la usará el prompt de Revisar.
    /// </summary>
    /// <exception cref="ArgumentException">Hay un identificador que no vale o repetido.</exception>
    public static (string Texto, string Lectura) Tramos(IReadOnlyList<TramoRedactar> tramos)
    {
        if (tramos.FirstOrDefault(t => !EsIdTramo(t.Id)) is not null)
            throw new ArgumentException("Hay un tramo con un identificador que no vale.", nameof(tramos));
        if (tramos.Select(t => t.Id).Distinct(StringComparer.Ordinal).Count() != tramos.Count)
            throw new ArgumentException("Hay tramos con el identificador repetido.", nameof(tramos));

        var (texto, cuantos) = Lineas(tramos.Select(t => $"[{t.Id}{(t.Fijo ? " " + MarcaFijo : "")}] {PromptRastreo.Campo(t.Texto, LargoTramo)}"), LargoDocumento);
        return (texto, LecturaTramos(cuantos, tramos.Count, tramos.Take(cuantos).Count(t => t.Fijo)));
    }

    /// <summary>Lo que dice el título de un bloque de tramos: cuántos van, cuántos son fijos y, si no caben todos, de cuántos.</summary>
    public static string LecturaTramos(int cuantos, int total, int fijos) =>
        (cuantos == total
            ? $"los {total}, en el orden del documento"
            : $"solo los {cuantos} primeros de {total}: no caben todos y los que no ves no se pueden cambiar")
        + $"; {fijos} con {MarcaFijo}, que no se pueden cambiar";

    /// <summary>Lo que dice el título del bloque de fallos.</summary>
    public static string LecturaFallos(int cuantos, int total) =>
        total == 0 ? LecturaSinFallos
        : cuantos == total ? $"los {total}: es una corrección"
        : $"solo los {cuantos} primeros de {total}: es una corrección";

    private static string Fallo(FalloRedactar fallo) =>
        $"- Documento: {PromptRastreo.Campo(fallo.Documento, 20)} | Tramo: {PromptRastreo.Campo(fallo.Tramo, LargoIdTramo)}"
        + $" | Cita: {PromptRastreo.Campo(fallo.Cita, LargoCampoFallo)} | Problema: {PromptRastreo.Campo(fallo.Problema, LargoCampoFallo)}"
        + $" | Arreglo: {PromptRastreo.Campo(fallo.Arreglo, LargoCampoFallo)}";

    /// <summary>Las líneas que caben enteras en <paramref name="largo"/>, con sus saltos: nunca media línea.</summary>
    private static (string Texto, int Cuantas) Lineas(IEnumerable<string> lineas, int largo)
    {
        var texto = new StringBuilder();
        var cuantas = 0;
        foreach (var linea in lineas)
        {
            var conSalto = cuantas == 0 ? linea.Length : linea.Length + 1;
            if (texto.Length + conSalto > largo) break;
            if (cuantas > 0) texto.Append('\n');
            texto.Append(linea);
            cuantas++;
        }
        return (texto.ToString(), cuantas);
    }

    [GeneratedRegex(PatronIdTramo, RegexOptions.CultureInvariant)]
    private static partial Regex IdTramo();
}
