using System.Text;
using System.Text.RegularExpressions;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;

namespace RadarEmpleo.Services.Rastreos;

/// <summary>
/// Reglas puras (ni disco ni BD ni reloj) sobre el informe que deja un rastreo lanzado desde la app: cuánto puede ocupar,
/// qué enlaces trae de fuera de los portales (<see cref="DominiosRastreo.EsDeLaLista"/>) y qué ofertas no se dan por
/// buenas. Un enlace de fuera es la vía para sacar datos cuando Eduardo hace clic en él.
/// </summary>
public static partial class ReglasInformeRastreo
{
    /// <summary>Lo que ocupa como mucho el informe, en UTF-8: 200 KB. Uno más grande no es un informe de rastreo.</summary>
    public const int TamanoMaximoBytes = 200 * 1024;

    /// <summary>¿Cabe el informe en <see cref="TamanoMaximoBytes"/>?</summary>
    public static bool CabeEnElTamano(string texto) => Encoding.UTF8.GetByteCount(texto) <= TamanoMaximoBytes;

    /// <summary>
    /// Los enlaces web (http o https) de <paramref name="textos"/> que no son de la lista, sin repetir (se comparan con
    /// <see cref="Enlaces.ParaComparar"/>) y en el orden en que salen. Cada texto puede ser un enlace suelto (los de la
    /// salida de Claude) o un texto entero (el informe). Un «http://» de un portal también es de fuera: la lista es de https.
    /// </summary>
    public static IReadOnlyList<string> EnlacesDeFuera(IEnumerable<string?> textos)
    {
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        var deFuera = new List<string>();
        foreach (var texto in textos)
        {
            if (texto is null) continue;
            foreach (Match coincidencia in EnlaceWeb().Matches(texto))
            {
                var enlace = coincidencia.Value.TrimEnd(FinalesDeEnlace);
                if (!DominiosRastreo.EsDeLaLista(enlace) && vistos.Add(Enlaces.ParaComparar(enlace) ?? enlace)) deFuera.Add(enlace);
            }
        }
        return deFuera;
    }

    /// <summary>
    /// De las ofertas leídas en el informe (sus enlaces), las que no se dan por buenas: su enlace no es de la lista, o no es
    /// el de ninguna oferta de la salida de Claude (<paramref name="enlacesDeLaSalida"/>): el informe y la respuesta tienen
    /// que decir lo mismo. Se comparan con <see cref="Enlaces.ParaComparar"/>. Devuelve los enlaces tal como están en el informe.
    /// </summary>
    public static IReadOnlyList<string> OfertasParaRevisar(IEnumerable<string> enlacesDelInforme, IEnumerable<string> enlacesDeLaSalida)
    {
        var deLaSalida = enlacesDeLaSalida.Select(Enlaces.ParaComparar).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return enlacesDelInforme
            .Where(e => !DominiosRastreo.EsDeLaLista(e) || Enlaces.ParaComparar(e) is not { } clave || !deLaSalida.Contains(clave))
            .ToList();
    }

    // Los mismos que AnalizadorRastreo: la puntuación con la que acaba una frase no es parte del enlace.
    private static readonly char[] FinalesDeEnlace = ['.', ',', ';', ':', '!', '?', '»', '”', '’', '*', '_'];

    [GeneratedRegex(@"https?://[^\s<>()\[\]""'`]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EnlaceWeb();
}
