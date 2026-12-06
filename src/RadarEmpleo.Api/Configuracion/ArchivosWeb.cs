namespace RadarEmpleo.Api.Configuracion;

/// <summary>
/// La app de Angular servida desde <c>wwwroot</c> (la demo y, en la F12, el PC y el móvil). Los archivos que dicen qué
/// versión hay (<c>index.html</c>, el manifiesto del service worker y el propio worker) van con <c>Cache-Control:
/// no-cache</c>: si el navegador los guardara sin preguntar, el móvil no se enteraría de que la web se ha recompilado. El
/// resto lleva un hash en el nombre y cambia de nombre con cada versión.
/// </summary>
public static class ArchivosWeb
{
    public static readonly IReadOnlySet<string> SinCache = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "index.html", "ngsw.json", "ngsw-worker.js", "safety-worker.js", "worker-basic.min.js", "manifest.webmanifest"
    };

    /// <summary>Para <c>UseStaticFiles</c> y <c>MapFallbackToFile</c>, que leen las mismas opciones.</summary>
    public static void Configurar(StaticFileOptions opciones) =>
        opciones.OnPrepareResponse = contexto =>
        {
            if (SinCache.Contains(contexto.File.Name))
                contexto.Context.Response.Headers.CacheControl = "no-cache";
        };
}
