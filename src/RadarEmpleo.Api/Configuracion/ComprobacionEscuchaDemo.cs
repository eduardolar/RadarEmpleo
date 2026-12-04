using System.Net;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace RadarEmpleo.Api.Configuracion;

/// <summary>
/// La red final de la demo: con el servidor ya escuchando, todas sus direcciones tienen que ser las de «Publico». Si algo
/// lo ha hecho escuchar en otra (<c>--urls</c>, <c>ASPNETCORE_HTTP_PORTS</c>, un <c>Listen</c> en el código…), la app no
/// llega a arrancar. Sin direcciones (el servidor en memoria de los tests) no hay nada que mirar. En Local no hace nada.
/// </summary>
public sealed class ComprobacionEscuchaDemo(IServer servidor, IServiceProvider servicios, IConfiguration configuracion)
    : IHostedLifecycleService
{
    public const string Mensaje =
        "En la demo el servidor solo puede escuchar por «Publico» (Kestrel:Endpoints:Publico:Url), y está escuchando en otra dirección.";

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        if (!ConfiguracionDemo.EsDemo(servicios)) return Task.CompletedTask;
        var direcciones = servidor.Features.Get<IServerAddressesFeature>()?.Addresses.ToList() ?? [];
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

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
