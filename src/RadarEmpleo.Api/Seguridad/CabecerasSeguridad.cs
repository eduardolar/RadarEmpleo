namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// Cabeceras de seguridad de todas las respuestas. Hoy, la política de contenido: solo imágenes propias, para que una
/// <c>&lt;img&gt;</c> remota (en un informe de rastreo, en el perfil o en lo que escribe Claude) no llegue a pedirse. El
/// front lleva la misma en su <c>index.html</c>; esta vale para lo que sirva la API (la app desde <c>wwwroot</c>).
/// </summary>
public static class CabecerasSeguridad
{
    /// <summary>La misma política que el <c>&lt;meta&gt;</c> de <c>web/src/index.html</c>.</summary>
    public const string PoliticaContenido = "img-src 'self' data:";

    /// <summary>
    /// Añade la política a las respuestas que no traigan ya la suya (el archivo de un documento lleva
    /// <c>frame-ancestors</c>). Se pone al empezar a responder: también sale en los errores.
    /// </summary>
    public static IApplicationBuilder UseCabecerasSeguridad(this IApplicationBuilder app) => app.Use((http, siguiente) =>
    {
        http.Response.OnStarting(() =>
        {
            var cabeceras = http.Response.Headers;
            if (cabeceras.ContentSecurityPolicy.Count == 0) cabeceras.ContentSecurityPolicy = PoliticaContenido;
            return Task.CompletedTask;
        });
        return siguiente(http);
    });
}
