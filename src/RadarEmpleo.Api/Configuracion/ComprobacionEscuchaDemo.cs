using System.Net;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace RadarEmpleo.Api.Configuracion;

/// <summary>
/// La red final de la demo: con el servidor ya escuchando, todas sus direcciones tienen que ser las de «Publico». Si algo
/// lo ha hecho escuchar en otra (<c>--urls</c>, <c>ASPNETCORE_HTTP_PORTS</c>, un <c>Listen</c> en el código…), la app no
/// llega a arrancar. Sin direcciones (el servidor en memoria de los tests) no hay nada que mirar. En Local, lo mismo con
/// la propia máquina (F12): «Local» y «Remoto» solo escuchan en loopback (<see cref="DeLoopback"/>), porque el móvil llega
/// por <c>tailscale serve</c> desde 127.0.0.1 y nada tiene que entrar desde la red.
/// </summary>
public sealed class ComprobacionEscuchaDemo(IServer servidor, IServiceProvider servicios, IConfiguration configuracion)
    : IHostedLifecycleService
{
    public const string Mensaje =
        "En la demo el servidor solo puede escuchar por «Publico» (Kestrel:Endpoints:Publico:Url), y está escuchando en otra dirección.";

    public const string MensajeLocal =
        "La API solo puede escuchar en la propia máquina (localhost, 127.0.0.1 o [::1]), y está escuchando en otra dirección. "
        + "El móvil entra por tailscale serve, que llega desde la propia máquina.";

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        var direcciones = servidor.Features.Get<IServerAddressesFeature>()?.Addresses.ToList() ?? [];
        if (!ConfiguracionDemo.EsDemo(servicios))
        {
            if (!direcciones.All(DeLoopback)) throw new InvalidOperationException(MensajeLocal);
            return Task.CompletedTask;
        }
        if (direcciones.Count > 0 && !SoloPublico(direcciones, configuracion[$"Kestrel:Endpoints:{ConfiguracionDemo.EndpointPublico}:Url"]))
            throw new InvalidOperationException(Mensaje);
        return Task.CompletedTask;
    }

    /// <summary>
    /// ¿Son todas de «Publico»? El mismo esquema y el mismo puerto; con el puerto 0 (lo elige el sistema), el mismo host y,
    /// si es una IP, una sola dirección.
    /// </summary>
    public static bool SoloPublico(IReadOnlyCollection<string> direcciones, string? publico)
    {
        if (!Uri.TryCreate(publico?.Replace("*", "localhost", StringComparison.Ordinal).Replace("+", "localhost", StringComparison.Ordinal),
                UriKind.Absolute, out var esperada)) return false;
        if (esperada.Port == 0 && IPAddress.TryParse(esperada.Host.Trim('[', ']'), out _) && direcciones.Count != 1) return false;
        return direcciones.All(direccion => Uri.TryCreate(direccion, UriKind.Absolute, out var uri)
            && uri.Scheme.Equals(esperada.Scheme, StringComparison.OrdinalIgnoreCase)
            && (esperada.Port == 0 ? uri.Host.Equals(esperada.Host, StringComparison.OrdinalIgnoreCase) : uri.Port == esperada.Port));
    }

    /// <summary>
    /// ¿Escucha la dirección solo en la propia máquina? «localhost» o una IP de loopback; «*», «+», «0.0.0.0», «[::]» o un
    /// nombre (Kestrel escucharía en todas las interfaces) no.
    /// </summary>
    public static bool DeLoopback(string? direccion) =>
        Uri.TryCreate(direccion, UriKind.Absolute, out var uri)
        && (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip)));

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
