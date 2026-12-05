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
