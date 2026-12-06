using Microsoft.AspNetCore.Mvc;
using RadarEmpleo.Services;

namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// Lo que se corta antes de mirar el token del móvil (F12, defensa en profundidad), con 403 y ProblemDetails. Solo en modo
/// Local (en la demo no hay Tailscale: allí todo llega por «Publico» y lo protege su limitador):
/// <list type="bullet">
/// <item>Cualquier petición con <see cref="CabeceraFunnel"/>, por cualquier canal: la pone Tailscale cuando la petición
/// llega desde internet por <c>tailscale funnel</c>, y la app nunca se abre a internet.</item>
/// <item>Cualquier petición del canal <see cref="CanalPeticion.Desconocido"/> (también los archivos de la web y
/// <c>canjear</c>): no es el PC ni el móvil (un <c>tailscale serve</c> apuntado al puerto del PC, un <c>Host</c> ajeno, el
/// remoto sin <c>Movil:DireccionRemota</c>…), así que ni con un token pasa.</item>
/// </list>
/// En el log solo van el método y la ruta, nunca las cabeceras, y como mucho un aviso por minuto de cada regla
/// (<see cref="AvisosLimitados"/>): cualquier web abierta en el PC podría provocarlos en bucle.
/// </summary>
public sealed class GuardiaCanalesMiddleware(RequestDelegate siguiente, ILogger<GuardiaCanalesMiddleware> registro)
{
    /// <summary>La que pone Tailscale en lo que llega por Funnel.</summary>
    public const string CabeceraFunnel = "Tailscale-Funnel-Request";

    public const string CodigoFunnel = "Funnel";
    public const string TituloFunnel = "RadarEmpleo no se abre desde internet.";
    public const string MensajeFunnel = "RadarEmpleo no se abre desde internet. Apaga Tailscale Funnel en el PC.";

    public const string CodigoCanalNoPermitido = "CanalNoPermitido";
    public const string TituloCanalNoPermitido = "Por aquí no se entra a RadarEmpleo.";
    public const string MensajeCanalNoPermitido =
        "Por aquí no se entra a RadarEmpleo. En el PC, ábrela en localhost; en el móvil, con la dirección del PC en Tailscale.";

    private readonly AvisosLimitados _avisosFunnel = new();
    private readonly AvisosLimitados _avisosCanal = new();

    public async Task InvokeAsync(HttpContext http, IClasificadorCanal clasificador, IProblemDetailsService problemas, IClock reloj)
    {
        if (http.Request.Headers.ContainsKey(CabeceraFunnel))
        {
            if (_avisosFunnel.Toca(reloj.AhoraUtc, out var callados))
                registro.LogWarning("Petición rechazada: ha llegado por Tailscale Funnel. {Metodo} {Ruta}.{Callados}",
                    http.Request.Method, AvisosLimitados.ParaLog(http.Request.Path.Value), AvisosLimitados.Sufijo(callados));
            await Rechazar(http, problemas, TituloFunnel, MensajeFunnel, CodigoFunnel);
            return;
        }

        if (clasificador.Canal(http) == CanalPeticion.Desconocido)
        {
            if (_avisosCanal.Toca(reloj.AhoraUtc, out var callados))
                registro.LogWarning("Petición rechazada: no llega ni por el canal del PC ni por el del móvil. {Metodo} {Ruta}.{Callados}",
                    http.Request.Method, AvisosLimitados.ParaLog(http.Request.Path.Value), AvisosLimitados.Sufijo(callados));
            await Rechazar(http, problemas, TituloCanalNoPermitido, MensajeCanalNoPermitido, CodigoCanalNoPermitido);
            return;
        }

        await siguiente(http);
    }

    private static async Task Rechazar(HttpContext http, IProblemDetailsService problemas, string titulo, string mensaje, string codigo)
    {
        http.Response.StatusCode = StatusCodes.Status403Forbidden;
        await problemas.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = titulo,
                Detail = mensaje,
                Type = "https://tools.ietf.org/html/rfc9110#section-15.5.4",
                Extensions = { ["codigo"] = codigo }
            }
        });
    }
}
