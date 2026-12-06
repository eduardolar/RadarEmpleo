using System.Net;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.Extensions.Options;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Movil;

namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// Reconoce el canal por el NOMBRE del endpoint de Kestrel: <c>Program.cs</c> marca cada conexión del endpoint
/// «Local», «Remoto» o «Publico» (la demo) con <see cref="MarcarCanal"/>, y aquí se lee esa marca de <see cref="IConnectionItemsFeature"/>.
/// Si la petición no trae esa característica (plan B), se compara el puerto local con los de
/// <c>Kestrel:Endpoints:Local:Url</c> y <c>…:Remoto:Url</c> leídos al arrancar (nunca un puerto escrito en el código).
/// Sin marca ni puerto conocido: <see cref="CanalPeticion.Desconocido"/>, que falla cerrado. Además (F12, defensa en
/// profundidad):
/// <list type="bullet">
/// <item>Local exige que la conexión venga de la propia máquina (loopback), con un <c>Host</c> de la propia máquina y sin
/// ninguna cabecera de proxy (<see cref="ConCabecerasDeProxy"/>): un <c>tailscale serve</c> apuntado por error a 5180
/// llega desde loopback, pero con el nombre del PC en la tailnet y sus cabeceras, y no cuenta como el PC.</item>
/// <item>Remoto exige el <c>Host</c> de <c>Movil:DireccionRemota</c> (el que deja <c>tailscale serve</c>): un proceso o una
/// web del PC que llame directo a <c>localhost:5181</c> no pasa, ni con un token. Sin esa dirección, ninguno. Se lee una
/// vez al arrancar de <see cref="OpcionesMovil"/>, como la que entra en <c>AllowedHosts</c>: cambiarla pide reiniciar.</item>
/// </list>
/// </summary>
public sealed class ClasificadorCanalKestrel : IClasificadorCanal
{
    /// <summary>Clave de la marca en los <c>Items</c> de la conexión.</summary>
    public const string ClaveCanal = "RadarEmpleo.Canal";

    private readonly string? _direccionRemota;
    private readonly int? _puertoLocal;
    private readonly int? _puertoRemoto;

    public ClasificadorCanalKestrel(IConfiguration configuracion, IOptions<OpcionesMovil> movil)
    {
        _direccionRemota = ReglasMovil.DireccionValida(movil.Value.DireccionRemota);
        _puertoLocal = Puerto(configuracion["Kestrel:Endpoints:Local:Url"]);
        _puertoRemoto = Puerto(configuracion["Kestrel:Endpoints:Remoto:Url"]);
    }

    public CanalPeticion Canal(HttpContext http) => PorEndpoint(http) switch
    {
        CanalPeticion.Local when !DelPc(http) => CanalPeticion.Desconocido,
        CanalPeticion.Remoto when !DelMovil(http) => CanalPeticion.Desconocido,
        var canal => canal
    };

    /// <summary>Desde la propia máquina, a uno de sus nombres y sin pasar por un proxy.</summary>
    private static bool DelPc(HttpContext http) =>
        http.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip)
        && HostDeLaMaquina(http.Request.Host.Host)
        && !ConCabecerasDeProxy(http.Request.Headers);

    /// <summary>Con el <c>Host</c> de <c>Movil:DireccionRemota</c> (sin mirar el puerto).</summary>
    private bool DelMovil(HttpContext http) =>
        _direccionRemota is { } direccion && http.Request.Host.Host.Equals(direccion, StringComparison.OrdinalIgnoreCase);

    /// <summary>«localhost», «127.0.0.1» o «[::1]», con o sin puerto (el puerto ya lo ha quitado <c>HostString.Host</c>).</summary>
    public static bool HostDeLaMaquina(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host is "127.0.0.1" or "[::1]";

    /// <summary>
    /// ¿Trae la petición alguna cabecera que ponga un proxy? <c>X-Forwarded-*</c>, <c>Forwarded</c> o <c>Tailscale-*</c>
    /// (<c>tailscale serve</c> pone <c>X-Forwarded-For/Proto/Host</c> y <c>Tailscale-User-*</c>). El proxy de <c>ng serve</c>
    /// (<c>web/proxy.conf.json</c>, sin <c>xfwd</c> ni <c>changeOrigin</c>) no añade ninguna y deja <c>Host: localhost:4200</c>.
    /// </summary>
    public static bool ConCabecerasDeProxy(IHeaderDictionary cabeceras) =>
        cabeceras.Keys.Any(nombre => nombre.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase)
            || nombre.Equals("Forwarded", StringComparison.OrdinalIgnoreCase)
            || nombre.StartsWith("Tailscale-", StringComparison.OrdinalIgnoreCase));

    private CanalPeticion PorEndpoint(HttpContext http)
    {
        if (http.Features.Get<IConnectionItemsFeature>() is { } conexion)
            return conexion.Items.TryGetValue(ClaveCanal, out var marca) && marca is CanalPeticion canal ? canal : CanalPeticion.Desconocido;

        var puerto = http.Connection.LocalPort;
        if (puerto != 0 && puerto == _puertoLocal) return CanalPeticion.Local;
        if (puerto != 0 && puerto == _puertoRemoto) return CanalPeticion.Remoto;
        return CanalPeticion.Desconocido;
    }

    /// <summary>Middleware de conexión que marca todo lo que entra por un endpoint con su canal.</summary>
    public static Func<ConnectionDelegate, ConnectionDelegate> MarcarCanal(CanalPeticion canal) => siguiente => conexion =>
    {
        conexion.Items[ClaveCanal] = canal;
        return siguiente(conexion);
    };

    private static int? Puerto(string? url) =>
        Uri.TryCreate(url?.Replace("*", "localhost", StringComparison.Ordinal).Replace("+", "localhost", StringComparison.Ordinal),
            UriKind.Absolute, out var uri) ? uri.Port : null;
}
