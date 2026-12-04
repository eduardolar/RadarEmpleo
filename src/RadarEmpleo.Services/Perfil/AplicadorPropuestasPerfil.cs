using System.Text;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Services.Perfil;

/// <summary>
/// Aplica al perfil las propuestas de MejorarPerfil que Eduardo ha aceptado (función pura, sin BD ni archivos). Los números de
/// línea son los del perfil del que salieron, así que se aplican todas sobre esa numeración: en cada línea, primero la
/// «Cambiar» o «Quitar» y detrás las «Anadir», en su orden. Después comprueba cada sección que ha cambiado con
/// <see cref="DocumentoPerfil.ValidarSeccion"/>: una a una valían, pero juntas pueden no valer (una raya que, al quitar la línea
/// en blanco de encima, se vuelve título).
/// </summary>
public static class AplicadorPropuestasPerfil
{
    public const string MensajeSeccionesCambiadas =
        "Esas propuestas juntas cambiarían las secciones del perfil, y eso la app no lo hace. Desmarca alguna.";
    public const string MensajeSeccionesCambiadasUna =
        "Esa propuesta cambiaría las secciones del perfil, y eso la app no lo hace, así que no se puede guardar.";
    public const string MensajeDemasiadoLargo =
        "Esas propuestas juntas dejarían el perfil en más de 60.000 caracteres, lo más que la app guarda. Desmarca alguna.";
    public const string MensajeDemasiadoLargoUna =
        "Esa propuesta dejaría el perfil en más de 60.000 caracteres, lo más que la app guarda, así que no se puede guardar.";

    /// <summary>
    /// La extensión del 400 con los ids de las propuestas que no se pueden guardar juntas (de menor a mayor), para que el
    /// front marque sus tarjetas: las de la sección que queda mal, o todas las aceptadas si es por el perfil entero.
    /// </summary>
    public const string ClaveEnConflicto = "propuestasEnConflicto";

    /// <param name="perfil">El perfil del que salieron las propuestas (el mismo hash).</param>
    /// <param name="aceptadas">Las que se guardan; de las demás, nada.</param>
    /// <returns>El texto nuevo, con el BOM y los saltos de línea de lo que no cambia tal cual.</returns>
    /// <exception cref="ValidacionException">
    /// Juntas dejan mal una sección, con la línea como en la F14a, o el perfil pasaría de
    /// <see cref="EscritorPerfil.MaximoCaracteres"/> (campo <c>ids</c>, con las que chocan en <see cref="ClaveEnConflicto"/>).
    /// </exception>
    public static string Aplicar(DocumentoPerfil perfil, IReadOnlyCollection<PropuestaPerfil> aceptadas)
    {
        var porLinea = aceptadas.ToLookup(p => p.Linea - 1);
        var texto = new StringBuilder(perfil.Bom);
        for (var i = 0; i < perfil.Lineas.Count; i++)
        {
            var linea = perfil.Lineas[i];
            var cambio = porLinea[i].FirstOrDefault(p => p.Tipo != TipoPropuestaPerfil.Anadir);
            var nuevas = porLinea[i].Where(p => p.Tipo == TipoPropuestaPerfil.Anadir).OrderBy(p => p.Id).Select(p => p.Despues).ToList();
            // Las añadidas llevan el salto de su línea; si es la última del archivo (sin salto), el primero que haya, y la
            // última añadida se queda sin él, como estaba.
            var salto = linea.Terminador.Length > 0 ? linea.Terminador
                : perfil.Lineas.Select(l => l.Terminador).FirstOrDefault(t => t.Length > 0) ?? "\n";
            if (cambio?.Tipo != TipoPropuestaPerfil.Quitar)
                texto.Append(cambio?.Despues ?? linea.Texto).Append(nuevas.Count > 0 ? salto : linea.Terminador);
            for (var n = 0; n < nuevas.Count; n++)
                texto.Append(nuevas[n]).Append(n < nuevas.Count - 1 ? salto : linea.Terminador);
        }

        var nuevo = DocumentoPerfil.Partir(texto.ToString());
        // Defensivo: SalidaMejorarPerfil ya descarta las que crean o tocan títulos «## », así que no debería pasar nunca.
        if (nuevo.Secciones.Count != perfil.Secciones.Count)
            throw EnConflicto(aceptadas.Count == 1 ? MensajeSeccionesCambiadasUna : MensajeSeccionesCambiadas, aceptadas);
        for (var s = 0; s < nuevo.Secciones.Count; s++)
        {
            var nucleo = nuevo.Nucleo(s);
            if (nucleo == perfil.Nucleo(s)) continue;
            try
            {
                DocumentoPerfil.ValidarSeccion(nucleo);
            }
            catch (ValidacionException error)
            {
                var tramo = perfil.Secciones[s];
                var enLaSeccion = aceptadas.Where(p => p.Linea - 1 >= tramo.LineaTitulo && p.Linea - 1 < tramo.Fin).ToList();
                throw EnConflicto(MensajeNoValen(nuevo.Secciones[s].Titulo, error.Message, enLaSeccion.Count == 1), enLaSeccion);
            }
        }
        // Lo cuenta como el escritor (con el BOM), que también lo rechazaría, pero así el 400 dice que es por la suma de las propuestas.
        var resultado = nuevo.Recomponer();
        if (resultado.Length > EscritorPerfil.MaximoCaracteres)
            throw EnConflicto(aceptadas.Count == 1 ? MensajeDemasiadoLargoUna : MensajeDemasiadoLargo, aceptadas);
        return resultado;
    }

    /// <summary>El 400 (campo <c>ids</c>) con los ids de <paramref name="propuestas"/> en <see cref="ClaveEnConflicto"/>.</summary>
    private static ValidacionException EnConflicto(string mensaje, IEnumerable<PropuestaPerfil> propuestas) => new(mensaje, "ids")
    {
        Extensiones = new Dictionary<string, object?> { [ClaveEnConflicto] = propuestas.Select(p => p.Id).Order().ToList() }
    };

    /// <summary>
    /// «Esas propuestas juntas no se pueden guardar: en la sección «Notas», la línea 2 («---») es una raya…», con el mensaje de
    /// <see cref="DocumentoPerfil.ValidarSeccion"/> (la línea contada como en el editor de la sección). Si solo es
    /// <paramref name="una"/>, «Esa propuesta no se puede guardar: …», sin hablar de juntarlas.
    /// </summary>
    public static string MensajeNoValen(string seccion, string mensaje, bool una = false) =>
        $"{(una ? "Esa propuesta" : "Esas propuestas juntas")} no se puede{(una ? "" : "n")} guardar: en la sección «{seccion}», "
        + $"{char.ToLowerInvariant(mensaje[0])}{mensaje[1..]}";
}
