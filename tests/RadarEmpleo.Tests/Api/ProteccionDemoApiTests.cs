using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Api.Seguridad;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// La demo publicada (F13, PR 9): limitador por IP (ráfaga → 429), cuerpo de 64 KB como mucho (→ 413), AllowedHosts
/// concreto al arrancar y la app de Angular servida desde <c>wwwroot</c> con el fallback de la SPA. En Local no hay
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
            Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Salud("203.0.113.10"), TestContext.Current.CancellationToken)).StatusCode);
        var respuesta = await cliente.SendAsync(Salud("203.0.113.10"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.TooManyRequests, respuesta.StatusCode);
        Assert.Equal("60", respuesta.Headers.RetryAfter?.ToString());
        var problema = await respuesta.Content.ReadFromJsonAsync<ProblemDetails>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(ProteccionDemo.MensajeDemasiadas, problema!.Detail);
        Assert.Equal(429, problema.Status);
        // Otra IP tiene su propia cuenta.
        Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Salud("203.0.113.20"), TestContext.Current.CancellationToken)).StatusCode);
    }

    /// <summary>Lo que el cliente ponga delante en X-Forwarded-For no cuenta: solo el último salto, el del proxy.</summary>
    [Fact]
    public async Task EnDemo_CambiarLaIpFalsaDeDelante_NoEsquivaElLimitador()
    {
        using var fabrica = new FabricaApi("Demo", configuracion: ConPeticiones(2));
        using var cliente = fabrica.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Salud("198.51.100.1, 203.0.113.10"), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Salud("198.51.100.2, 203.0.113.10"), TestContext.Current.CancellationToken)).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await cliente.SendAsync(Salud("198.51.100.3, 203.0.113.10"), TestContext.Current.CancellationToken)).StatusCode);
    }

    /// <summary>Las IPv6 de la misma red /64 comparten cuenta: cambiar la parte del final no esquiva el limitador.</summary>
    [Fact]
    public async Task EnDemo_IpsV6DeLaMismaRed64_CompartenCuenta_YOtraRedSigue()
    {
        using var fabrica = new FabricaApi("Demo", configuracion: ConPeticiones(2));
        using var cliente = fabrica.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Salud("2001:db8:1:2::1"), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Salud("2001:db8:1:2:aaaa::2"), TestContext.Current.CancellationToken)).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await cliente.SendAsync(Salud("2001:db8:1:2:ffff:ffff:ffff:ffff"), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Salud("2001:db8:1:3::1"), TestContext.Current.CancellationToken)).StatusCode);
    }

    [Theory]
    [InlineData("203.0.113.10", "203.0.113.10")]
    [InlineData("::ffff:203.0.113.10", "203.0.113.10")]
    [InlineData("2001:db8:1:2::1", "20010DB800010002")]
    [InlineData("2001:db8:1:2:ffff:ffff:ffff:ffff", "20010DB800010002")]
    [InlineData("2001:db8:1:3::1", "20010DB800010003")]
    [InlineData("::1", "0000000000000000")]
    [InlineData(null, "")]
    public void Clave_AgrupaLasIpv6PorRed64_YLasIpv4VanPorIp(string? ip, string esperada) =>
        Assert.Equal(esperada, ProteccionDemo.Clave(ip is null ? null : IPAddress.Parse(ip)));

    [Fact]
    public async Task EnLocal_NoHayLimitador()
    {
        using var fabrica = new FabricaApi(configuracion: ConPeticiones(2));
        using var cliente = fabrica.CreateClient();

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Salud("203.0.113.10"), TestContext.Current.CancellationToken)).StatusCode);
    }

    private static StringContent Cuerpo(long bytes) =>
        new("{\"x\":\"" + new string('a', (int)bytes - 8) + "\"}", Encoding.UTF8, "application/json");

    [Fact]
    public async Task EnDemo_UnCuerpoDeMasDe64Kb_Da413_SinCrearNada()
    {
        using var fabrica = new FabricaApi("Demo");
        using var cliente = fabrica.CreateClient();
        var antes = await cliente.GetStringAsync("/api/candidaturas", TestContext.Current.CancellationToken);

        var respuesta = await cliente.PostAsync("/api/candidaturas", Cuerpo(ProteccionDemo.MaximoCuerpoBytes + 1), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, respuesta.StatusCode);
        var problema = await respuesta.Content.ReadFromJsonAsync<ProblemDetails>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(ProteccionDemo.MensajeCuerpoGrande, problema!.Detail);
        Assert.Equal(antes, await cliente.GetStringAsync("/api/candidaturas", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task EnDemo_UnCuerpoDe64KbJustos_NoDa413()
    {
        using var fabrica = new FabricaApi("Demo");
        using var cliente = fabrica.CreateClient();

        var respuesta = await cliente.PostAsync("/api/candidaturas", Cuerpo(ProteccionDemo.MaximoCuerpoBytes), TestContext.Current.CancellationToken);

        Assert.NotEqual(HttpStatusCode.RequestEntityTooLarge, respuesta.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [Fact]
    public async Task EnLocal_UnCuerpoGrande_NoDa413()
    {
        using var fabrica = new FabricaApi();
        using var cliente = fabrica.CreateClient();

        var respuesta = await cliente.PostAsync("/api/candidaturas", Cuerpo(ProteccionDemo.MaximoCuerpoBytes + 1), TestContext.Current.CancellationToken);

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
        // La BD en el temporal, como la Curriculum de la fábrica: así la Curriculum queda dentro de la carpeta de la BD y
        // vale también fuera de Windows (allí no hay temporal del perfil), y lo que falla es AllowedHosts.
        var bd = Path.Combine(Path.GetTempPath(), $"radar-demo-{Guid.NewGuid():N}.db");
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

        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.SendAsync(otro, TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(bueno, TestContext.Current.CancellationToken)).StatusCode);
    }

    /// <summary>
    /// En la demo no hay Tailscale: la cabecera de Funnel no cambia nada (ni 403 ni aviso en el log; la ráfaga la para el
    /// limitador de siempre).
    /// </summary>
    [Fact]
    public async Task EnDemo_LaCabeceraDeFunnel_NoCambiaNada()
    {
        using var fabrica = new FabricaApi("Demo", configuracion: new Dictionary<string, string?> { ["AllowedHosts"] = "radar-demo.ejemplo.es" });
        using var cliente = fabrica.CreateClient();
        async Task<(HttpStatusCode, string)> Pedir(bool conFunnel)
        {
            var peticion = new HttpRequestMessage(HttpMethod.Get, "/api/candidaturas");
            peticion.Headers.Host = "radar-demo.ejemplo.es";
            if (conFunnel) peticion.Headers.Add(GuardiaCanalesMiddleware.CabeceraFunnel, "?1");
            var respuesta = await cliente.SendAsync(peticion, TestContext.Current.CancellationToken);
            return (respuesta.StatusCode, await respuesta.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        var sin = await Pedir(conFunnel: false);
        Assert.Equal(HttpStatusCode.OK, sin.Item1);
        Assert.Equal(sin, await Pedir(conFunnel: true));
    }

    [Fact]
    public async Task ConWwwroot_SirveLaApp_YRecargarUnaRutaDeLaSpaDaIndex_PeroLaApiSigueDando404()
    {
        var raiz = Path.Combine(Path.GetTempPath(), $"radar-tests-wwwroot-{Guid.NewGuid():N}");
        Directory.CreateDirectory(raiz);
        try
        {
            const string indice = "<!doctype html><title>RadarEmpleo</title>";
            File.WriteAllText(Path.Combine(raiz, "index.html"), indice);
            File.WriteAllText(Path.Combine(raiz, "main.js"), "console.log(1);");
            using var fabrica = new FabricaApi();
            using var conWeb = fabrica.WithWebHostBuilder(b => b.UseWebRoot(raiz));
            using var cliente = conWeb.CreateClient();

            Assert.Equal(indice, await cliente.GetStringAsync("/", TestContext.Current.CancellationToken));
            var tablero = await cliente.GetAsync("/tablero", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, tablero.StatusCode);
            Assert.Equal(indice, await tablero.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            Assert.Equal(CabecerasSeguridad.PoliticaContenido, tablero.Headers.GetValues("Content-Security-Policy").Single());
            Assert.Equal("console.log(1);", await cliente.GetStringAsync("/main.js", TestContext.Current.CancellationToken));
            Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync("/api/no-existe", TestContext.Current.CancellationToken)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync("/no-existe.js", TestContext.Current.CancellationToken)).StatusCode);
        }
        finally
        {
            Directory.Delete(raiz, recursive: true);
        }
    }

    [Fact]
    public async Task SinWwwroot_NoHayFallback()
    {
        using var fabrica = new FabricaApi();
        using var cliente = fabrica.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync("/tablero", TestContext.Current.CancellationToken)).StatusCode);
    }
}
