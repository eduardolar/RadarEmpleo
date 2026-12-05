namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// Cabeceras de seguridad de todas las respuestas, de la API y de la app que se sirve desde <c>wwwroot</c>:
/// <list type="bullet">
/// <item>La política de contenido (<see cref="PoliticaContenido"/>): todo propio, para que una <c>&lt;img&gt;</c>, un
/// script o una petición a otra web (en un informe de rastreo, en el perfil o en lo que escribe Claude) no lleguen a
/// pedirse, y que ninguna otra web meta la app en un marco. El archivo de un documento lleva la suya
/// (<c>frame-ancestors 'self'</c>, para verse en el visor de la ficha) y no se toca. Scalar (solo en Development y por el
/// PC) lleva la de antes, <see cref="PoliticaScalar"/>: su página trae scripts en línea.</item>
/// <item><c>X-Content-Type-Options: nosniff</c> y <c>Referrer-Policy: no-referrer</c>: al abrir el enlace de una
/// oferta, el portal no sabe desde qué dirección se ha hecho clic.</item>
/// <item><c>Strict-Transport-Security</c> cuando la petición ha llegado por HTTPS y no a localhost (la demo, tras su proxy, con
/// <c>X-Forwarded-Proto</c>); por HTTP (la app en el PC y en el móvil) no se manda, que el navegador la ignora.</item>
/// </list>
/// El front lleva en su <c>index.html</c> una política menos estricta para <c>ng serve</c>; con las dos, el navegador
/// aplica ambas.
/// </summary>
public static class CabecerasSeguridad
{
    /// <summary>
    /// Todo propio. Los estilos en línea hacen falta: Angular y Material los ponen en los componentes y en el
    /// <c>index.html</c> compilado. Las fuentes (@fontsource) van en <c>wwwroot</c>; <c>data:</c> por si alguna va incrustada.
    /// </summary>
    public const string PoliticaContenido =
        "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; font-src 'self' data:; connect-src 'self'; "
        + "object-src 'none'; base-uri 'self'; frame-ancestors 'none'";

    /// <summary>La de <c>/scalar</c>: solo imágenes propias, como antes de la política entera.</summary>
    public const string PoliticaScalar = "img-src 'self' data:";

    /// <summary>Un año: la demo siempre va por HTTPS.</summary>
    public const string TransporteEstricto = "max-age=31536000";

    /// <summary>
    /// Añade las cabeceras a las respuestas que no traigan ya la suya (el archivo de un documento lleva su política y su
    /// <c>nosniff</c>). Se pone al empezar a responder: también salen en los errores.
    /// </summary>
    public static IApplicationBuilder UseCabecerasSeguridad(this IApplicationBuilder app) => app.Use((http, siguiente) =>
    {
        http.Response.OnStarting(() =>
        {
            var cabeceras = http.Response.Headers;
            if (cabeceras.ContentSecurityPolicy.Count == 0)
                cabeceras.ContentSecurityPolicy = http.Request.Path.StartsWithSegments("/scalar") ? PoliticaScalar : PoliticaContenido;
            if (cabeceras.XContentTypeOptions.Count == 0) cabeceras.XContentTypeOptions = "nosniff";
            if (cabeceras["Referrer-Policy"].Count == 0) cabeceras["Referrer-Policy"] = "no-referrer";
            // Se mira al responder: en la demo, ProteccionDemo ya ha leído X-Forwarded-Proto. Como UseHsts, nunca a
            // localhost: el navegador la guardaría para todos los puertos del PC.
            if (http.Request.IsHttps && !EsLoopback(http.Request.Host.Host) && cabeceras.StrictTransportSecurity.Count == 0)
                cabeceras.StrictTransportSecurity = TransporteEstricto;
            return Task.CompletedTask;
        });
        return siguiente(http);
    });

    /// <summary>«localhost», «127.0.0.1» o «::1» (con o sin corchetes): los que excluye <c>UseHsts</c>.</summary>
    private static bool EsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host is "127.0.0.1" or "::1" or "[::1]";
}
