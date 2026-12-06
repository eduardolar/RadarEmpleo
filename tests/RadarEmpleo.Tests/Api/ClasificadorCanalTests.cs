using System.Net;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Services.Movil;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// <see cref="ClasificadorCanalKestrel"/> sin Kestrel: la marca del endpoint, el plan B por puerto, el loopback y, desde la
/// F12, el <c>Host</c> y las cabeceras de proxy de cada canal.
/// </summary>
public class ClasificadorCanalTests
{
    private const string Direccion = "radar-pc.tail0000.ts.net";

    private static readonly ClasificadorCanalKestrel Clasificador = Crear(Direccion);

    private static ClasificadorCanalKestrel Crear(string? direccion) => new(new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?>
        {
            ["Kestrel:Endpoints:Local:Url"] = "http://localhost:6100",
            ["Kestrel:Endpoints:Remoto:Url"] = "http://localhost:6101"
        }).Build(), Options.Create(new OpcionesMovil { DireccionRemota = direccion }));

    private sealed class Elementos : IConnectionItemsFeature
    {
        public IDictionary<object, object?> Items { get; set; } = new Dictionary<object, object?>();
    }

    /// <summary>Por defecto, con el <c>Host</c> que le toca a cada canal: localhost en el PC y la dirección en el móvil.</summary>
    private static DefaultHttpContext Peticion(CanalPeticion? marca, string ip = "127.0.0.1", int puerto = 0, string? host = null)
    {
        var http = new DefaultHttpContext();
        http.Request.Host = new HostString(host ?? (marca == CanalPeticion.Remoto || puerto == 6101 ? Direccion : "localhost:6100"));
        http.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        http.Connection.LocalPort = puerto;
        if (marca is { } canal)
        {
            var elementos = new Elementos();
            elementos.Items[ClasificadorCanalKestrel.ClaveCanal] = canal;
            http.Features.Set<IConnectionItemsFeature>(elementos);
        }
        return http;
    }

    [Theory]
    [InlineData("127.0.0.1", CanalPeticion.Local)]
    [InlineData("::1", CanalPeticion.Local)]
    [InlineData("192.168.1.20", CanalPeticion.Desconocido)]
    [InlineData("10.0.0.5", CanalPeticion.Desconocido)]
    public void Local_SoloDesdeLaPropiaMaquina(string ip, CanalPeticion esperado)
    {
        Assert.Equal(esperado, Clasificador.Canal(Peticion(CanalPeticion.Local, ip)));
    }

    [Fact]
    public void Remoto_SigueSiendoRemotoDesdeFuera()
    {
        Assert.Equal(CanalPeticion.Remoto, Clasificador.Canal(Peticion(CanalPeticion.Remoto, "192.168.1.20")));
    }

    [Fact]
    public void SinMarcaConLaCaracteristica_EsDesconocido()
    {
        var http = Peticion(null);
        http.Features.Set<IConnectionItemsFeature>(new Elementos());
        Assert.Equal(CanalPeticion.Desconocido, Clasificador.Canal(http));
    }

    [Theory]
    [InlineData(6100, "127.0.0.1", CanalPeticion.Local)]
    [InlineData(6100, "192.168.1.20", CanalPeticion.Desconocido)]
    [InlineData(6101, "127.0.0.1", CanalPeticion.Remoto)]
    [InlineData(5180, "127.0.0.1", CanalPeticion.Desconocido)]
    public void PlanB_PorElPuertoDeLaConfiguracion(int puerto, string ip, CanalPeticion esperado)
    {
        Assert.Equal(esperado, Clasificador.Canal(Peticion(null, ip, puerto)));
    }

    [Fact]
    public void ElOrigen_SoloManualPorElPc()
    {
        IClasificadorCanal clasificador = Clasificador;
        Assert.Equal(Domain.Origen.Manual, clasificador.Origen(Peticion(CanalPeticion.Local)));
        Assert.Equal(Domain.Origen.Movil, clasificador.Origen(Peticion(CanalPeticion.Local, "192.168.1.20")));
        Assert.Equal(Domain.Origen.Movil, clasificador.Origen(Peticion(CanalPeticion.Remoto)));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("localhost:6100")]
    [InlineData("LOCALHOST:4200")]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.1:6100")]
    [InlineData("[::1]")]
    [InlineData("[::1]:6100")]
    public void Local_ConLosHostsDeLaMaquina_EsLocal(string host)
    {
        Assert.Equal(CanalPeticion.Local, Clasificador.Canal(Peticion(CanalPeticion.Local, host: host)));
    }

    /// <summary>Un <c>tailscale serve</c> apuntado por error a 5180: llega desde loopback, pero con otro <c>Host</c>.</summary>
    [Theory]
    [InlineData(Direccion)]
    [InlineData("radar.otra-web.example")]
    [InlineData("192.168.1.20:6100")]
    [InlineData("localhost.otra-web.example")]
    [InlineData("")]
    public void Local_ConUnHostAjeno_EsDesconocido(string host)
    {
        Assert.Equal(CanalPeticion.Desconocido, Clasificador.Canal(Peticion(CanalPeticion.Local, host: host)));
    }

    [Theory]
    [InlineData("X-Forwarded-For", "100.101.102.103")]
    [InlineData("X-Forwarded-Proto", "https")]
    [InlineData("X-Forwarded-Host", Direccion)]
    [InlineData("x-forwarded-for", "100.101.102.103")]
    [InlineData("Forwarded", "for=100.101.102.103")]
    [InlineData("Tailscale-User-Login", "ana@ejemplo.example")]
    [InlineData("Tailscale-User-Name", "Ana")]
    [InlineData("tailscale-headers-info", "https://tailscale.com/s/serve-headers")]
    public void Local_ConUnaCabeceraDeProxy_EsDesconocido(string cabecera, string valor)
    {
        var http = Peticion(CanalPeticion.Local);
        http.Request.Headers[cabecera] = valor;
        Assert.Equal(CanalPeticion.Desconocido, Clasificador.Canal(http));
    }

    [Theory]
    [InlineData(Direccion)]
    [InlineData("RADAR-PC.tail0000.ts.net")]
    [InlineData(Direccion + ":443")]
    public void Remoto_ConElHostDeLaDireccion_EsRemoto(string host)
    {
        Assert.Equal(CanalPeticion.Remoto, Clasificador.Canal(Peticion(CanalPeticion.Remoto, host: host)));
    }

    /// <summary>Un proceso o una web del PC que llame directo al puerto del móvil.</summary>
    [Theory]
    [InlineData("localhost:6101")]
    [InlineData("127.0.0.1")]
    [InlineData("otro-pc.tail0000.ts.net")]
    [InlineData("radar-pc.tail0000.ts.net.otra-web.example")]
    [InlineData("")]
    public void Remoto_ConOtroHost_EsDesconocido(string host)
    {
        Assert.Equal(CanalPeticion.Desconocido, Clasificador.Canal(Peticion(CanalPeticion.Remoto, host: host)));
    }

    /// <summary>Sin una <c>Movil:DireccionRemota</c> válida, nada es el móvil (tampoco por el plan B del puerto).</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("*.tail0000.ts.net")]
    public void Remoto_SinDireccionRemota_EsDesconocido(string? direccion)
    {
        var clasificador = Crear(direccion);
        Assert.Equal(CanalPeticion.Desconocido, clasificador.Canal(Peticion(CanalPeticion.Remoto)));
        Assert.Equal(CanalPeticion.Desconocido, clasificador.Canal(Peticion(null, puerto: 6101)));
        Assert.Equal(CanalPeticion.Local, clasificador.Canal(Peticion(CanalPeticion.Local)));
    }

    /// <summary>Lo que deja el proxy de <c>ng serve</c> (<c>web/proxy.conf.json</c>): sigue siendo el PC.</summary>
    [Fact]
    public void Local_ComoLoDejaElProxyDeNgServe_EsLocal()
    {
        var http = Peticion(CanalPeticion.Local, host: "localhost:4200");
        http.Request.Headers.Origin = "http://localhost:4200";
        http.Request.Headers["Sec-Fetch-Site"] = "same-origin";
        Assert.Equal(CanalPeticion.Local, Clasificador.Canal(http));
    }
}
