using Microsoft.AspNetCore.Mvc;
using RadarEmpleo.Services.Movil;

namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// Por cualquier canal que no sea «Local» (el remoto del móvil y, fallando cerrado, el desconocido), cada petición a
/// <c>/api</c> y a <c>/health</c> exige en <see cref="Cabecera"/> el token de un móvil vinculado y no desvinculado; si no,
/// 401 con <c>codigo: "MovilNoVinculado"</c> y el mismo texto exista o no el móvil. La única excepción es
/// <see cref="RutaCanjear"/>, con la que el móvil consigue su token. Los archivos de la web pasan sin token (no llevan datos
/// y una navegación no puede mandar cabeceras). Ni el token ni su cabecera se escriben nunca en el log. Solo se usa en
/// modo Local: la demo no tiene remoto.
/// </summary>
public sealed class TokenMovilMiddleware(RequestDelegate siguiente, ILogger<TokenMovilMiddleware> registro)
{
    public const string Cabecera = "X-Radar-Token";
    public const string RutaCanjear = "/api/movil/canjear";

    /// <summary>Clave en <c>HttpContext.Items</c> del id del móvil de la petición (para «Desvincular este móvil»).</summary>
    public const string ClaveDispositivo = "RadarEmpleo.DispositivoMovil";

    public const string Titulo = "Este móvil no está vinculado.";
    public const string Mensaje = "Este móvil ya no está vinculado. Vincúlalo otra vez desde Ajustes, en el PC.";

    public async Task InvokeAsync(HttpContext http, IClasificadorCanal clasificador, DispositivosMovilService dispositivos,
        IProblemDetailsService problemas)
    {
        if (!Protegida(http.Request.Path) || clasificador.Canal(http) == CanalPeticion.Local)
        {
            await siguiente(http);
            return;
        }

        var token = http.Request.Headers[Cabecera];
        if (await dispositivos.ValidarAsync(token.Count == 1 ? token[0] : null, http.RequestAborted) is { } id)
        {
            http.Items[ClaveDispositivo] = id;
            await siguiente(http);
            return;
        }

        registro.LogWarning("Petición sin un móvil vinculado por el canal remoto: {Metodo} {Ruta}.", http.Request.Method, http.Request.Path);
        http.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await problemas.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = Titulo,
                Detail = Mensaje,
                Type = "https://tools.ietf.org/html/rfc9110#section-15.5.2",
                Extensions = { ["codigo"] = CodigosMovil.NoVinculado }
            }
        });
    }

    /// <summary>Lo que lleva datos: todo <c>/api</c> (salvo <see cref="RutaCanjear"/>, con o sin barra final) y <c>/health</c>.</summary>
    private static bool Protegida(PathString ruta)
    {
        if (ruta.StartsWithSegments(RutaCanjear, out var resto) && (!resto.HasValue || resto.Value == "/")) return false;
        return ruta.StartsWithSegments("/api") || ruta.StartsWithSegments("/health");
    }
}
