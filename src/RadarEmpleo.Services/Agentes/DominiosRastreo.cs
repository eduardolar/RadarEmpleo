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

    /// <summary>
    /// Los parámetros que identifican la oferta en los portales que los usan, con la forma exacta de su valor: el
    /// <c>jk</c> de Indeed (<c>/viewjob?jk=</c>, 16 cifras hexadecimales), el <c>jl</c> de Glassdoor
    /// (<c>/job-listing/…htm?jl=</c>, un número) y el <c>gh_jid</c> de Greenhouse (un número). Los demás portales llevan
    /// la oferta en la ruta.
    /// </summary>
    private static readonly Dictionary<string, (string Parametro, Regex Valor)> ParametrosDeOferta = new(StringComparer.OrdinalIgnoreCase)
    {
        ["es.indeed.com"] = ("jk", new Regex(@"\A[0-9a-f]{16}\z", RegexOptions.CultureInvariant)),
        ["glassdoor.es"] = ("jl", Numero),
        ["www.glassdoor.es"] = ("jl", Numero),
        ["boards.greenhouse.io"] = ("gh_jid", Numero),
        ["job-boards.greenhouse.io"] = ("gh_jid", Numero),
        ["job-boards.eu.greenhouse.io"] = ("gh_jid", Numero)
    };

    /// <summary>
    /// ¿Lleva <paramref name="enlace"/>, de un portal de la lista (<see cref="EsDeLaLista"/>), datos de más tras la «?» o la
    /// «#»? («https://jobs.lever.co/acme/1?d=salario-32000» los lleva: el servidor es de la lista, pero el enlace puede
    /// sacar datos al hacer clic). Solo vale, como mucho, el parámetro que identifica la oferta en su portal
    /// (<see cref="ParametrosDeOferta"/>), una vez y con su forma exacta; una «#» o una «?» vacías no cuentan.
    /// No se quitan (decisión del 05/12): los formatos de los portales cambian y quitar un parámetro que no conocemos
    /// puede romper el enlace de la oferta; la oferta se aparta con un aviso y Eduardo decide. Un enlace que no es de la
    /// lista da false: ese ya se aparta por ser de fuera.
    /// </summary>
    public static bool EnlaceConDatos(string? enlace)
    {
        if (!EsDeLaLista(enlace)) return false;
        var uri = new Uri(enlace!.Trim(), UriKind.Absolute);
        if (uri.Fragment.Length > 1) return true;
        var consulta = uri.Query.TrimStart('?');
        if (consulta.Length == 0) return false;
        return !(ParametrosDeOferta.TryGetValue(uri.Host, out var deOferta)
            && consulta.Split('=') is [var nombre, var valor]
            && nombre == deOferta.Parametro && deOferta.Valor.IsMatch(valor));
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
