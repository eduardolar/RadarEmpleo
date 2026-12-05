using System.Globalization;
using System.Net;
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
    /// Los enlaces de <paramref name="textos"/> que no son de la lista, sin repetir (se comparan con
    /// <see cref="Enlaces.ParaComparar"/>) y en el orden en que salen. Cada texto puede ser un enlace suelto (los de la
    /// salida de Claude) o un texto entero (el informe). Un «http://» de un portal también es de fuera: la lista es de https.
    /// Y cualquier otro esquema («search-ms:», «ms-word:», «file:»...): abre el Explorador o Word contra un servidor de
    /// fuera. Las entidades HTML («&amp;#115;earch-ms:», «&amp;colon;») se resuelven antes: ver <see cref="SinEntidades"/>.
    /// </summary>
    public static IReadOnlyList<string> EnlacesDeFuera(IEnumerable<string?> textos)
    {
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        var deFuera = new List<string>();
        foreach (var texto in textos)
        {
            if (texto is null) continue;
            foreach (Match coincidencia in EnlaceConEsquema().Matches(SinEntidades(texto)))
            {
                var enlace = coincidencia.Value.TrimEnd(FinalesDeEnlace);
                if (!DominiosRastreo.EsDeLaLista(enlace) && vistos.Add(Enlaces.ParaComparar(enlace) ?? enlace)) deFuera.Add(enlace);
            }
        }
        return deFuera;
    }

    /// <summary>
    /// Las entidades HTML resueltas como lo haría el navegador en un <c>href</c>. <see cref="WebUtility.HtmlDecode"/> no
    /// entiende las de HTML5 («&amp;colon;») ni las numéricas sin punto y coma («&amp;#58»), que el navegador sí acepta: esas
    /// se resuelven antes (las de nombre, solo con su punto y coma, como en un atributo). Un tabulador o un salto que sale
    /// de una entidad se quita, como hace el navegador en una dirección.
    /// </summary>
    private static string SinEntidades(string texto) =>
        WebUtility.HtmlDecode(EntidadSuelta().Replace(texto, entidad =>
        {
            if (entidad.Groups["nombre"].Success) return EntidadesConNombre[entidad.Groups["nombre"].Value];
            var esHex = entidad.Groups["hex"].Success;
            var cifras = esHex ? entidad.Groups["hex"].Value : entidad.Groups["dec"].Value;
            if (cifras.Length > 7
                || !int.TryParse(cifras, esHex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var codigo)
                || codigo is 0 or > 0x10FFFF or (>= 0xD800 and <= 0xDFFF)) return entidad.Value;
            return codigo is 9 or 10 or 13 ? "" : char.ConvertFromUtf32(codigo);
        }));

    private static readonly Dictionary<string, string> EntidadesConNombre = new(StringComparer.Ordinal)
    {
        ["colon"] = ":", ["sol"] = "/", ["period"] = ".", ["commat"] = "@", ["num"] = "#", ["quest"] = "?", ["equals"] = "=",
        ["percnt"] = "%", ["lpar"] = "(", ["rpar"] = ")", ["Tab"] = "", ["NewLine"] = "",
    };

    [GeneratedRegex(@"&(?:#[xX](?<hex>[0-9a-fA-F]+)|#(?<dec>[0-9]+));?|&(?<nombre>colon|sol|period|commat|num|quest|equals|percnt|lpar|rpar|Tab|NewLine);",
        RegexOptions.CultureInvariant)]
    private static partial Regex EntidadSuelta();

    /// <summary>Lo que puede desviarse la fecha de un archivo de las horas de la ejecución que lo escribió.</summary>
    public static readonly TimeSpan MargenFechaInforme = TimeSpan.FromMinutes(2);

    /// <summary>
    /// ¿Escribió ese informe esa ejecución? El nombre no basta: una ejecución cancelada antes de escribir deja su nombre
    /// apuntado, y otro (un /empleo a mano, la tarea de los lunes) puede crear después un archivo que se llame igual. Solo
    /// es suyo si se modificó mientras corría: entre su inicio y su fin (o <paramref name="ahoraUtc"/>, si sigue en curso),
    /// con <see cref="MargenFechaInforme"/> de margen. Sin fecha del archivo, o si la ejecución no llegó a empezar, no.
    /// </summary>
    public static bool EsDeLaEjecucion(DateTime? modificadoUtc, DateTime? inicioUtc, DateTime? finUtc, DateTime ahoraUtc) =>
        modificadoUtc is { } modificado && inicioUtc is { } inicio
        && modificado >= inicio - MargenFechaInforme
        && modificado <= (finUtc ?? ahoraUtc) + MargenFechaInforme;

    /// <summary>Lo que se le dice a Eduardo de una oferta apartada porque su enlace no es de un portal de la lista.</summary>
    public const string MotivoEnlaceDeFuera = "El enlace no es de un portal conocido: ábrelo con cuidado.";

    /// <summary>La oferta está en el informe pero no en la respuesta de Claude: el informe y la respuesta tienen que decir lo mismo.</summary>
    public const string MotivoNoEstaEnLaRespuesta = "No estaba en la respuesta de Claude.";

    /// <summary>El rastreo no acabó bien (salida no válida, cancelado, sin tiempo…): nadie ha validado lo que trae su informe.</summary>
    public const string MotivoRastreoSinTerminar = "El rastreo no terminó bien y nadie ha comprobado esta oferta.";

    /// <summary>
    /// Por qué una oferta guardada de un informe de la app no se da por buena, o null si se da: su enlace no es de la lista
    /// (<see cref="MotivoEnlaceDeFuera"/>, que es lo primero que se mira); no hay salida que valga
    /// (<paramref name="enlacesDeLaSalida"/> a null, <see cref="MotivoRastreoSinTerminar"/>); o no es el enlace de ninguna
    /// oferta de la salida (<see cref="MotivoNoEstaEnLaRespuesta"/>). Los de la salida van ya en la forma de
    /// <see cref="ParaCruzar"/>.
    /// </summary>
    public static string? MotivoParaApartar(string enlace, IReadOnlySet<string>? enlacesDeLaSalida) =>
        !DominiosRastreo.EsDeLaLista(enlace) ? MotivoEnlaceDeFuera
        : enlacesDeLaSalida is null ? MotivoRastreoSinTerminar
        : Enlaces.ParaComparar(enlace) is { } clave && enlacesDeLaSalida.Contains(clave) ? null
        : MotivoNoEstaEnLaRespuesta;

    /// <summary>Los enlaces de la salida de Claude en la forma en que se comparan (<see cref="Enlaces.ParaComparar"/>).</summary>
    public static IReadOnlySet<string> ParaCruzar(IEnumerable<string> enlacesDeLaSalida) =>
        enlacesDeLaSalida.Select(Enlaces.ParaComparar).OfType<string>().ToHashSet(StringComparer.Ordinal);

    // Los mismos que AnalizadorRastreo: la puntuación con la que acaba una frase no es parte del enlace.
    private static readonly char[] FinalesDeEnlace = ['.', ',', ';', ':', '!', '?', '»', '”', '’', '*', '_'];

    // Un enlace: un esquema seguido de «//» («https://», «smb://»), o uno de los que abren algo sin «//» («ms-word:»,
    // «search-ms:», «file:»...) pegado a lo que sigue. Así «Pega: sin salario», «Salario:40k» o «Stack:C#» no son enlaces.
    [GeneratedRegex(@"(?<![a-z0-9+.-])(?:[a-z][a-z0-9+.-]*://(?=[^\s<>()\[\]""'`*_])|(?:file|data|vbscript|javascript|jscript|livescript|search-ms|search|ms-[a-z0-9-]+|mailto|tel|callto|sip|sips|skype|smb|ftp|sftp|ldap|telnet|news|nntp|jar|view-source|res|mhtml|shell):(?=[^\s<>()\[\]""'`*_:.,;!?]))[^\s<>()\[\]""'`]*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EnlaceConEsquema();
}
