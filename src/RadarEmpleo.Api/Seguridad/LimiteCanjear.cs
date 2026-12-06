using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// El limitador de <see cref="TokenMovilMiddleware.RutaCanjear"/> (F12): <see cref="PorMinuto"/> canjes por minuto para
/// todo canjear, no por IP. Detrás de <c>tailscale serve</c> todo llega desde 127.0.0.1 y aún no se sabe si
/// <c>X-Forwarded-For</c> es fiable (paso 0); con un solo código pendiente a la vez, el global basta. Al pasarse, el 429
/// con <c>Retry-After</c> de <see cref="Configuracion.ProteccionDemo"/>.
/// </summary>
public static class LimiteCanjear
{
    /// <summary>El nombre de la política, para <c>[EnableRateLimiting]</c> en la acción.</summary>
    public const string Politica = "canjear";

    /// <summary>Canjes por minuto, entre todos los móviles.</summary>
    public const int PorMinuto = 5;

    /// <summary>Añade la política: una ventana fija de un minuto, sin cola, compartida por todas las peticiones.</summary>
    public static void Registrar(RateLimiterOptions opciones) =>
        opciones.AddFixedWindowLimiter(Politica, o =>
        {
            o.PermitLimit = PorMinuto;
            o.Window = TimeSpan.FromMinutes(1);
            o.QueueLimit = 0;
        });
}
