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

    /// <summary>Las reglas de <c>--allowedTools</c>, una por dominio: <c>WebFetch(domain:…)</c>. Nunca <c>WebFetch</c> suelto.</summary>
    public static readonly string ReglasWebFetch = string.Join(',', Todos.Select(d => $"WebFetch(domain:{d})"));
}
