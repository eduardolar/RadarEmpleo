using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RadarEmpleo.Api.Seguridad;

namespace RadarEmpleo.Api.Configuracion;

/// <summary>
/// Lo que protege la demo publicada del abuso (F13, PR 9): la IP real que pone el proxy de Render (con un número fijo de
/// saltos), un limitador de peticiones por IP y otro más estricto para las escrituras (ráfaga → 429) y un cuerpo de 64 KB como mucho (→ 413). Solo en la demo:
/// en Local no se añade nada de eso. En los dos modos, las políticas con nombre de cada acción (la de canjear el código
/// del móvil, <see cref="LimiteCanjear"/>), con el mismo 429.
/// </summary>
public static class ProteccionDemo
{
    /// <summary>El cuerpo más grande que admite la demo: de sobra para cualquier formulario de la app.</summary>
    public const long MaximoCuerpoBytes = 64 * 1024;

    /// <summary>Peticiones por minuto y por IP si la configuración no dice otra cosa.</summary>
    public const int PeticionesPorMinutoPorDefecto = 300;

    /// <summary>Escrituras (POST, PUT, PATCH y DELETE) por minuto y por IP si la configuración no dice otra cosa.</summary>
    public const int EscriturasPorMinutoPorDefecto = 30;

    /// <summary>Proxies de confianza delante de la app si la configuración no dice otra cosa (el de Render).</summary>
    public const int SaltosProxyPorDefecto = 1;

    public const string MensajeDemasiadas = "Demasiadas peticiones seguidas. Espera un minuto y vuelve a intentarlo.";
    public const string MensajeCuerpoGrande = "La petición es demasiado grande para la demo.";

    /// <summary>
    /// Registra el limitador: una ventana de un minuto por IP con <c>Demo:PeticionesPorMinuto</c> peticiones y, encadenada,
    /// otra con <c>Demo:EscriturasPorMinuto</c> solo para lo que cambia algo (las lecturas no cuentan en ella), con la misma
    /// clave por IP; solo en la demo. Se lee al resolver las opciones, para que valga también la configuración de los tests.
    /// En los dos modos, la política de <see cref="LimiteCanjear"/>.
    /// </summary>
    public static void Registrar(IServiceCollection servicios)
    {
        servicios.AddRateLimiter(LimiteCanjear.Registrar);
        servicios.AddOptions<RateLimiterOptions>().Configure<IConfiguration, IServiceProvider>((opciones, configuracion, proveedor) =>
        {
            opciones.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            opciones.OnRejected = (contexto, cancelacion) =>
            {
                contexto.HttpContext.Response.Headers.RetryAfter = "60";
                return new ValueTask(Problema(contexto.HttpContext, StatusCodes.Status429TooManyRequests, MensajeDemasiadas));
            };
            if (!ConfiguracionDemo.EsDemo(proveedor)) return;
            var porMinuto = configuracion.GetValue("Demo:PeticionesPorMinuto", PeticionesPorMinutoPorDefecto);
            var escriturasPorMinuto = configuracion.GetValue("Demo:EscriturasPorMinuto", EscriturasPorMinutoPorDefecto);
            opciones.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                PartitionedRateLimiter.Create<HttpContext, string>(http => PorMinuto(Clave(http.Connection.RemoteIpAddress), porMinuto)),
                PartitionedRateLimiter.Create<HttpContext, string>(http => EsEscritura(http.Request.Method)
                    ? PorMinuto(Clave(http.Connection.RemoteIpAddress), escriturasPorMinuto)
                    : RateLimitPartition.GetNoLimiter("")));
        });
    }

    private static RateLimitPartition<string> PorMinuto(string clave, int permitidas) =>
        RateLimitPartition.GetFixedWindowLimiter(clave,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permitidas, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });

    /// <summary>¿Cambia algo la petición? POST, PUT, PATCH y DELETE (GET, HEAD y OPTIONS no).</summary>
    public static bool EsEscritura(string metodo) =>
        HttpMethods.IsPost(metodo) || HttpMethods.IsPut(metodo) || HttpMethods.IsPatch(metodo) || HttpMethods.IsDelete(metodo);

    /// <summary>
    /// La cuenta del limitador: una por IPv4 (también si llega como IPv6 con la IPv4 dentro), y una por red /64 en IPv6,
    /// que un cliente suele tener entera y podría ir cambiando de dirección para esquivar el límite.
    /// </summary>
    public static string Clave(IPAddress? ip) =>
        ip is { AddressFamily: AddressFamily.InterNetworkV6 } v6 && !v6.IsIPv4MappedToIPv6
            ? Convert.ToHexString(v6.GetAddressBytes(), 0, 8)
            : ip?.MapToIPv4().ToString() ?? "";

    /// <summary>
    /// En la demo, al principio de la tubería: la IP del cliente sale de <c>X-Forwarded-For</c> mirando solo los
    /// <c>Demo:SaltosProxy</c> últimos saltos (los que añade el proxy; lo que el cliente ponga delante no cuenta), luego
    /// el tope del cuerpo y el limitador. En Local, solo el limitador, que allí únicamente tiene las políticas con nombre.
    /// </summary>
    public static void Usar(WebApplication app)
    {
        if (ConfiguracionDemo.EsDemo(app.Services)) UsarProxyYCuerpo(app);
        app.UseRateLimiter();
    }

    private static void UsarProxyYCuerpo(WebApplication app)
    {
        var opcionesProxy = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = app.Configuration.GetValue("Demo:SaltosProxy", SaltosProxyPorDefecto)
        };
        // La dirección del proxy de Render no se conoce de antemano: se confía en los saltos, no en su IP.
        opcionesProxy.KnownIPNetworks.Clear();
        opcionesProxy.KnownProxies.Clear();
        app.UseForwardedHeaders(opcionesProxy);
        app.Use(LimitarCuerpo);
    }

    /// <summary>
    /// 413 si el cuerpo dice ser más grande que <see cref="MaximoCuerpoBytes"/>; si no lo dice (por trozos), el servidor
    /// corta al pasar del tope, con el mismo mensaje. El tope queda fijo con <see cref="TopeFijo"/>: un
    /// <c>[RequestSizeLimit]</c> mayor (el de 1 MB del texto de la oferta) no lo puede volver a subir.
    /// </summary>
    private static async Task LimitarCuerpo(HttpContext http, RequestDelegate siguiente)
    {
        if (http.Request.ContentLength > MaximoCuerpoBytes)
        {
            await Problema(http, StatusCodes.Status413PayloadTooLarge, MensajeCuerpoGrande);
            return;
        }
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } tope)
        {
            tope.MaxRequestBodySize = MaximoCuerpoBytes;
            http.Features.Set<IHttpMaxRequestBodySizeFeature>(new TopeFijo(tope));
        }
        try
        {
            await siguiente(http);
        }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge && !http.Response.HasStarted)
        {
            http.Response.Clear();
            await Problema(http, StatusCodes.Status413PayloadTooLarge, MensajeCuerpoGrande);
        }
    }

    /// <summary>
    /// El tope del cuerpo de la demo: deja bajarlo (un <c>[RequestSizeLimit]</c> más pequeño sigue valiendo), pero nunca
    /// subirlo por encima de <see cref="MaximoCuerpoBytes"/>; sin tope (<c>null</c>) también se queda en el máximo.
    /// </summary>
    public sealed class TopeFijo(IHttpMaxRequestBodySizeFeature original) : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => original.IsReadOnly;

        public long? MaxRequestBodySize
        {
            get => original.MaxRequestBodySize;
            set => original.MaxRequestBodySize = value is { } v && v < MaximoCuerpoBytes ? v : MaximoCuerpoBytes;
        }
    }

    private static Task Problema(HttpContext http, int estado, string detalle)
    {
        http.Response.StatusCode = estado;
        return http.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails { Status = estado, Detail = detalle }
        }).AsTask();
    }
}
