using System.Net;
using RadarEmpleo.Api.Configuracion;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// <c>AllowedHosts</c> en modo Local, contra el DNS rebinding: concreto siempre (con «*» o vacío la API no arranca) y, si
/// ninguna configuración lo dice, <see cref="ConfiguracionLocal.HostsPorDefecto"/> (lo de no cargar
/// <c>appsettings.json</c> está en <see cref="ConfiguracionTests"/>).
/// </summary>
public sealed class HostsPermitidosApiTests
{
    [Theory]
    [InlineData("*")]
    [InlineData("")]
    [InlineData("localhost;*")]
    [InlineData("*.ejemplo.es")]
    public void EnLocal_SinAllowedHostsConcreto_NoArrancaNiCreaLaBd(string hosts)
    {
        var bd = Path.Combine(Path.GetTempPath(), $"radar-hosts-{Guid.NewGuid():N}.db");
        using var fabrica = new FabricaApi(configuracion: new Dictionary<string, string?>
        {
            ["RadarEmpleo:RutaBaseDatos"] = bd,
            ["AllowedHosts"] = hosts
        });

        var error = Assert.Throws<InvalidOperationException>(() => fabrica.Services);

        Assert.Equal(ConfiguracionDemo.MensajeHostsPermitidosLocal, error.Message);
        Assert.False(File.Exists(bd));
    }

    [Theory]
    [InlineData("localhost", HttpStatusCode.OK)]
    [InlineData("127.0.0.1:5180", HttpStatusCode.OK)]
    [InlineData("[::1]", HttpStatusCode.OK)]
    [InlineData("radar.otra-web.example", HttpStatusCode.BadRequest)]
    public async Task EnLocal_SoloLosHostsDeLaMaquina(string host, HttpStatusCode esperado)
    {
        using var fabrica = new FabricaApi();
        using var cliente = fabrica.CreateClient();
        var peticion = new HttpRequestMessage(HttpMethod.Get, "/health");
        peticion.Headers.Host = host;

        Assert.Equal(esperado, (await cliente.SendAsync(peticion, TestContext.Current.CancellationToken)).StatusCode);
    }
}
