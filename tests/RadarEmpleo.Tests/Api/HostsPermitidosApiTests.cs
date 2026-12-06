using System.Net;
using RadarEmpleo.Api.Configuracion;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// <c>AllowedHosts</c> en modo Local, contra el DNS rebinding: concreto siempre (con «*» o vacío la API no arranca) y, si
/// ninguna configuración lo dice, <see cref="ConfiguracionLocal.HostsPorDefecto"/> (lo de no cargar
/// <c>appsettings.json</c> está en <see cref="ConfiguracionTests"/>). En Local, <c>Movil:DireccionRemota</c> se añade sola
/// (<see cref="ConfiguracionLocal.PermitirDireccionRemota"/>); en la demo, nunca.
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

    private const string Direccion = "radar-pc.tail0000.ts.net";

    private static async Task<HttpStatusCode> Salud(FabricaApi fabrica, string host)
    {
        using var cliente = fabrica.CreateClient();
        var peticion = new HttpRequestMessage(HttpMethod.Get, "/health");
        peticion.Headers.Host = host;
        return (await cliente.SendAsync(peticion, TestContext.Current.CancellationToken)).StatusCode;
    }

    [Theory]
    [InlineData(Direccion, Direccion, HttpStatusCode.OK)]
    [InlineData(Direccion, "RADAR-PC.tail0000.ts.net:443", HttpStatusCode.OK)]
    [InlineData(" RADAR-PC.tail0000.ts.net ", Direccion, HttpStatusCode.OK)]
    [InlineData(Direccion, "otro-pc.tail0000.ts.net", HttpStatusCode.BadRequest)]
    [InlineData("", Direccion, HttpStatusCode.BadRequest)]
    [InlineData("*.tail0000.ts.net", Direccion, HttpStatusCode.BadRequest)]
    [InlineData("https://radar-pc.tail0000.ts.net", Direccion, HttpStatusCode.BadRequest)]
    public async Task EnLocal_LaDireccionRemota_EntraEnAllowedHosts_SoloSiEsUnNombreValido(string direccion, string host, HttpStatusCode esperado)
    {
        using var fabrica = new FabricaApi(configuracion: new Dictionary<string, string?> { ["Movil:DireccionRemota"] = direccion });

        Assert.Equal(esperado, await Salud(fabrica, host));
        // Los de siempre siguen valiendo.
        Assert.Equal(HttpStatusCode.OK, await Salud(fabrica, "localhost:5190"));
    }

    [Fact]
    public async Task EnLocal_ConLaDireccionYaEnAllowedHosts_NoPasaNada()
    {
        using var fabrica = new FabricaApi(configuracion: new Dictionary<string, string?>
        {
            ["Movil:DireccionRemota"] = Direccion,
            ["AllowedHosts"] = $"localhost;{Direccion}"
        });

        Assert.Equal(HttpStatusCode.OK, await Salud(fabrica, Direccion));
        Assert.Equal(HttpStatusCode.BadRequest, await Salud(fabrica, "127.0.0.1"));
    }

    [Fact]
    public async Task EnLaDemo_LaDireccionRemota_NoEntraEnAllowedHosts()
    {
        using var fabrica = new FabricaApi("Demo", configuracion: new Dictionary<string, string?>
        {
            ["AllowedHosts"] = "radar-demo.ejemplo.es",
            ["Movil:DireccionRemota"] = Direccion
        });

        Assert.Equal(HttpStatusCode.BadRequest, await Salud(fabrica, Direccion));
        Assert.Equal(HttpStatusCode.OK, await Salud(fabrica, "radar-demo.ejemplo.es"));
    }
}
