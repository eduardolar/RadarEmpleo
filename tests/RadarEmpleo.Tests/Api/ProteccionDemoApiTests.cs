using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using RadarEmpleo.Api.Configuracion;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// La demo publicada (F13, PR 9): limitador por IP (ráfaga → 429), cuerpo de 64 KB como mucho (→ 413), AllowedHosts
/// concreto al arrancar. En Local no hay
/// limitador ni tope de cuerpo.
/// </summary>
public sealed class ProteccionDemoApiTests
{
    private static Dictionary<string, string?> ConPeticiones(int porMinuto) =>
        new() { ["Demo:PeticionesPorMinuto"] = porMinuto.ToString() };

    private static HttpRequestMessage Salud(string ip)
    {
        var peticion = new HttpRequestMessage(HttpMethod.Get, "/health");
        peticion.Headers.Add("X-Forwarded-For", ip);
        return peticion;
    }

    [Fact]
    public async Task EnDemo_UnaRafagaDesdeLaMismaIp_Da429_YOtraIpSigue()
    {
        using var fabrica = new FabricaApi("Demo", configuracion: ConPeticiones(3));
        using var cliente = fabrica.CreateClient();

        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Salud("203.0.113.10"))).StatusCode);
        var respuesta = await cliente.SendAsync(Salud("203.0.113.10"));

        Assert.Equal(HttpStatusCode.TooManyRequests, respuesta.StatusCode);
        Assert.Equal("60", respuesta.Headers.RetryAfter?.ToString());
        var problema = await respuesta.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal(ProteccionDemo.MensajeDemasiadas, problema!.Detail);
        Assert.Equal(429, problema.Status);
        // Otra IP tiene su propia cuenta.
        Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Salud("203.0.113.20"))).StatusCode);
    }

    /// <summary>Lo que el cliente ponga delante en X-Forwarded-For no cuenta: solo el último salto, el del proxy.</summary>
    [Fact]
    public async Task EnDemo_CambiarLaIpFalsaDeDelante_NoEsquivaElLimitador()
    {
        using var fabrica = new FabricaApi("Demo", configuracion: ConPeticiones(2));
        using var cliente = fabrica.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Salud("198.51.100.1, 203.0.113.10"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Salud("198.51.100.2, 203.0.113.10"))).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await cliente.SendAsync(Salud("198.51.100.3, 203.0.113.10"))).StatusCode);
    }

    [Fact]
    public async Task EnLocal_NoHayLimitador()
    {
        using var fabrica = new FabricaApi(configuracion: ConPeticiones(2));
        using var cliente = fabrica.CreateClient();

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Salud("203.0.113.10"))).StatusCode);
    }

    private static StringContent Cuerpo(long bytes) =>
        new("{\"x\":\"" + new string('a', (int)bytes - 8) + "\"}", Encoding.UTF8, "application/json");

    [Fact]
    public async Task EnDemo_UnCuerpoDeMasDe64Kb_Da413_SinCrearNada()
    {
        using var fabrica = new FabricaApi("Demo");
        using var cliente = fabrica.CreateClient();
        var antes = await cliente.GetStringAsync("/api/candidaturas");

        var respuesta = await cliente.PostAsync("/api/candidaturas", Cuerpo(ProteccionDemo.MaximoCuerpoBytes + 1));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, respuesta.StatusCode);
        var problema = await respuesta.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal(ProteccionDemo.MensajeCuerpoGrande, problema!.Detail);
        Assert.Equal(antes, await cliente.GetStringAsync("/api/candidaturas"));
    }

    [Fact]
    public async Task EnDemo_UnCuerpoDe64KbJustos_NoDa413()
    {
        using var fabrica = new FabricaApi("Demo");
        using var cliente = fabrica.CreateClient();

        var respuesta = await cliente.PostAsync("/api/candidaturas", Cuerpo(ProteccionDemo.MaximoCuerpoBytes));

        Assert.NotEqual(HttpStatusCode.RequestEntityTooLarge, respuesta.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [Fact]
    public async Task EnLocal_UnCuerpoGrande_NoDa413()
    {
        using var fabrica = new FabricaApi();
        using var cliente = fabrica.CreateClient();

        var respuesta = await cliente.PostAsync("/api/candidaturas", Cuerpo(ProteccionDemo.MaximoCuerpoBytes + 1));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("")]
    [InlineData("radar-demo.ejemplo.es;*")]
    [InlineData("*.ejemplo.es")]
    [InlineData("radar-demo.ejemplo.es;")]
    public void EnDemo_SinAllowedHostsConcreto_NoArrancaNiCreaLaBd(string hosts)
    {
        var bd = Path.Combine(Path.GetTempPath(), $"radar-demo-{Guid.NewGuid():N}", "radar.db");
        using var fabrica = new FabricaApi("Demo", configuracion: new Dictionary<string, string?>
        {
            ["RadarEmpleo:RutaBaseDatos"] = bd,
            ["AllowedHosts"] = hosts
        });

        var error = Assert.Throws<InvalidOperationException>(() => fabrica.Services);

        Assert.Equal(ConfiguracionDemo.MensajeHostsPermitidos, error.Message);
        Assert.False(File.Exists(bd));
    }

    [Theory]
    [InlineData("radar-demo.ejemplo.es", true)]
    [InlineData("radar-demo.ejemplo.es; localhost", true)]
    [InlineData(null, false)]
    [InlineData(" ", false)]
    [InlineData("*", false)]
    public void HostsConcretos_SoloNombresSinComodines(string? hosts, bool esperado) =>
        Assert.Equal(esperado, ConfiguracionDemo.HostsConcretos(hosts));

    [Fact]
    public async Task EnDemo_UnHostQueNoEstaEnAllowedHosts_Da400()
    {
        using var fabrica = new FabricaApi("Demo", configuracion: new Dictionary<string, string?> { ["AllowedHosts"] = "radar-demo.ejemplo.es" });
        using var cliente = fabrica.CreateClient();

        var otro = new HttpRequestMessage(HttpMethod.Get, "/health");
        otro.Headers.Host = "otro.ejemplo.es";
        var bueno = new HttpRequestMessage(HttpMethod.Get, "/health");
        bueno.Headers.Host = "radar-demo.ejemplo.es";

        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.SendAsync(otro)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(bueno)).StatusCode);
    }
}
