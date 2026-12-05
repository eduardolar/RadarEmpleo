using System.Text.RegularExpressions;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Los únicos sitios que el Rastreo puede abrir con WebFetch (decisión de Eduardo del 29/11): los portales que usa el
/// cazador de ofertas y las webs de empleo de empresas de Greenhouse, Lever, Ashby y Workable. Sin LinkedIn. La lista es
/// fija y vive en código: ni la configuración ni una petición la amplían. Van los nombres de servidor enteros (con su
/// «www.» o su «es.»), por si Claude compara el dominio de la regla tal cual, sin subdominios. WebSearch va sin límite.
/// </summary>
public static class DominiosRastreo
{
    /// <summary>Los portales de empleo: Tecnoempleo, InfoJobs, Indeed, Jooble y Glassdoor.</summary>
    public static readonly IReadOnlyList<string> Portales =
    [
        "tecnoempleo.com", "www.tecnoempleo.com",
        "infojobs.net", "www.infojobs.net",
        "es.indeed.com",
        "es.jooble.org",
        "glassdoor.es", "www.glassdoor.es"
    ];

    /// <summary>Las webs de empleo de las empresas: Greenhouse, Lever, Ashby y Workable.</summary>
    public static readonly IReadOnlyList<string> WebsDeEmpresas =
    [
        "boards.greenhouse.io", "job-boards.greenhouse.io", "job-boards.eu.greenhouse.io",
        "jobs.lever.co", "jobs.eu.lever.co",
        "jobs.ashbyhq.com",
        "apply.workable.com", "jobs.workable.com"
    ];

    public static readonly IReadOnlyList<string> Todos = [.. Portales, .. WebsDeEmpresas];

    /// <summary>
    /// ¿Es <paramref name="enlace"/> una dirección https de uno de los servidores de <see cref="Todos"/>? El servidor
    /// tiene que ser exactamente uno de la lista (sin subdominios de más), como en las reglas de WebFetch; lo que va
    /// delante de una «@» no cuenta («https://infojobs.net@otro.example» es de «otro.example») y, además, un enlace con
    /// usuario delante del servidor nunca es de la lista. Un enlace de fuera es la vía para sacar datos cuando Eduardo
    /// hace clic: las ofertas que lo traen no se dan por buenas.
    /// </summary>
    public static bool EsDeLaLista(string? enlace) =>
        Uri.TryCreate(enlace?.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort
        && uri.UserInfo.Length == 0
        && Todos.Contains(uri.Host, StringComparer.OrdinalIgnoreCase);

    // Antes que ParametrosDeOferta: los campos estáticos se inician en orden.
    private static readonly Regex Numero = new(@"\A[0-9]{1,20}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Hexadecimal16 = new(@"\A[0-9a-f]{16}\z", RegexOptions.CultureInvariant);
    private static readonly Regex NombreEmpresa = new(@"\A[a-z0-9][a-z0-9-]{0,99}\z", RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, Regex> DeIndeed = new(StringComparer.Ordinal) { ["jk"] = Hexadecimal16, ["vjk"] = Hexadecimal16 };
    private static readonly Dictionary<string, Regex> DeGlassdoor = new(StringComparer.Ordinal) { ["jl"] = Numero, ["jobListingId"] = Numero };
    private static readonly Dictionary<string, Regex> DeGreenhouse = new(StringComparer.Ordinal)
    {
        ["gh_jid"] = Numero, ["for"] = NombreEmpresa, ["token"] = Numero
    };

    /// <summary>
    /// Los parámetros que identifican la oferta en los portales que los usan, con la forma exacta de su valor: el
    /// <c>jk</c> y el <c>vjk</c> de Indeed (16 cifras hexadecimales), el <c>jl</c> y el <c>jobListingId</c> de Glassdoor
    /// (un número) y, en Greenhouse, el <c>gh_jid</c> (un número) o la pareja <c>for</c> (la empresa) y <c>token</c> (un
    /// número) de sus webs incrustadas. Los demás portales llevan la oferta en la ruta.
    /// </summary>
    private static readonly Dictionary<string, Dictionary<string, Regex>> ParametrosDeOferta = new(StringComparer.OrdinalIgnoreCase)
    {
        ["es.indeed.com"] = DeIndeed,
        ["glassdoor.es"] = DeGlassdoor,
        ["www.glassdoor.es"] = DeGlassdoor,
        ["boards.greenhouse.io"] = DeGreenhouse,
        ["job-boards.greenhouse.io"] = DeGreenhouse,
        ["job-boards.eu.greenhouse.io"] = DeGreenhouse
    };

    /// <summary>
    /// Los parámetros de seguimiento que los portales añaden a sus enlaces (lista cerrada, más los <c>utm_*</c>): no
    /// identifican la oferta y no se tienen en cuenta si su valor es una palabra corta (<see cref="ValorDeSeguimiento"/>).
    /// </summary>
    public static readonly IReadOnlySet<string> ParametrosDeSeguimiento = new HashSet<string>(StringComparer.Ordinal)
    {
        "from", "vjs", "src", "lever-source", "lever-origin", "applicationOrigin", "page", "sortBy", "ckey", "rgn", "pos", "sid"
    };

    private static readonly Regex Utm = new(@"\Autm_[a-z]{1,20}\z", RegexOptions.CultureInvariant);
    private static readonly Regex ValorDeSeguimiento = new(@"\A[A-Za-z0-9_.+\-]{1,60}\z", RegexOptions.CultureInvariant);

    /// <summary>Más parámetros que estos ya no es un enlace de oferta normal.</summary>
    private const int MaximoParametros = 8;

    /// <summary>
    /// ¿Lleva <paramref name="enlace"/>, de un portal de la lista (<see cref="EsDeLaLista"/>), datos de más tras la «?» o la
    /// «#»? («https://jobs.lever.co/acme/1?d=salario-32000» los lleva: el servidor es de la lista, pero el enlace puede
    /// sacar datos al hacer clic). Valen, cada uno una sola vez: los parámetros que identifican la oferta en su portal
    /// (<see cref="ParametrosDeOferta"/>) con su forma exacta, y los de seguimiento (<see cref="ParametrosDeSeguimiento"/> y
    /// <c>utm_*</c>) con un valor de una palabra corta. Una «#» o una «?» vacías no cuentan; cualquier otra «#» sí.
    /// No se quitan (decisión del 05/12): los formatos de los portales cambian y quitar un parámetro que no conocemos
    /// puede romper el enlace de la oferta; la oferta se aparta con un aviso y Eduardo decide. El prompt del Rastreo pide
    /// el enlace sin nada de esto. Un enlace que no es de la lista da false: ese ya se aparta por ser de fuera.
    /// Límites aceptados: un parámetro de seguimiento puede llevar una palabra corta de datos (su valor no se puede fijar),
    /// y los datos metidos en la ruta («https://jobs.lever.co/acme/salario-32000») no se detectan: la ruta de cada
    /// portal no tiene una forma que se pueda comprobar.
    /// </summary>
    public static bool EnlaceConDatos(string? enlace)
    {
        if (!EsDeLaLista(enlace)) return false;
        var uri = new Uri(enlace!.Trim(), UriKind.Absolute);
        if (uri.Fragment.Length > 1) return true;
        var consulta = uri.Query.TrimStart('?');
        if (consulta.Length == 0) return false;

        var partes = consulta.Split('&');
        if (partes.Length > MaximoParametros) return true;
        var deOferta = ParametrosDeOferta.GetValueOrDefault(uri.Host);
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parte in partes)
        {
            if (parte.Split('=') is not [var nombre, var valor] || !vistos.Add(nombre)) return true;
            var vale = deOferta?.TryGetValue(nombre, out var forma) == true
                ? forma.IsMatch(valor)
                : (ParametrosDeSeguimiento.Contains(nombre) || Utm.IsMatch(nombre)) && ValorDeSeguimiento.IsMatch(valor);
            if (!vale) return true;
        }
        // La web incrustada de Greenhouse identifica la oferta con la pareja: uno sin el otro no es su forma.
        return vistos.Contains("for") != vistos.Contains("token");
    }

    /// <summary>Las reglas de <c>--allowedTools</c>, una por dominio: <c>WebFetch(domain:…)</c>. Nunca <c>WebFetch</c> suelto.</summary>
    public static readonly string ReglasWebFetch = string.Join(',', Todos.Select(d => $"WebFetch(domain:{d})"));

    /// <summary>
    /// Las reglas de <c>--disallowedTools</c> que cierran las webs que Claude abre sin preguntar
    /// (<see cref="WebsPreaprobadasClaude"/>): un <c>WebFetch(domain:…)</c> por servidor, salvo los de <see cref="Todos"/>,
    /// que nunca se bloquean. Las reglas deny se miran antes que los hosts preaprobados, así que estas sí cierran.
    /// </summary>
    public static readonly string ReglasWebFetchDenegadas = ReglasDenegadasPara(WebsPreaprobadasClaude.Servidores);

    /// <summary>Las reglas deny de <paramref name="preaprobadas"/>, sin los servidores de <see cref="Todos"/>.</summary>
    internal static string ReglasDenegadasPara(IEnumerable<string> preaprobadas) => string.Join(',',
        preaprobadas.Except(Todos, StringComparer.OrdinalIgnoreCase).Select(d => $"WebFetch(domain:{d})"));
}
