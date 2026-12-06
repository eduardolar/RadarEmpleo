using System.Net;
using Microsoft.AspNetCore.Hosting;
using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Api.Seguridad;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// La web de <c>wwwroot</c> como PWA (F12, PR 7): lo que dice qué versión hay va sin caché, el manifiesto sale con su
/// tipo, y el worker y el manifiesto llevan la política de contenido de siempre (todo propio, así que cargan). Por el
/// remoto, sin el token del móvil, la web carga y la API no.
/// </summary>
public sealed class WebEstaticaApiTests : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"radar-tests-pwa-{Guid.NewGuid():N}");

    public WebEstaticaApiTests()
    {
        Directory.CreateDirectory(_raiz);
        File.WriteAllText(Path.Combine(_raiz, "index.html"), "<!doctype html><title>RadarEmpleo</title>");
        File.WriteAllText(Path.Combine(_raiz, "ngsw.json"), "{}");
        File.WriteAllText(Path.Combine(_raiz, "ngsw-worker.js"), "self;");
        File.WriteAllText(Path.Combine(_raiz, "manifest.webmanifest"), """{"name":"RadarEmpleo"}""");
        File.WriteAllText(Path.Combine(_raiz, "main-ABC123.js"), "console.log(1);");
    }

    public void Dispose() => Directory.Delete(_raiz, recursive: true);

    private HttpClient Cliente(FabricaApi fabrica) => fabrica.WithWebHostBuilder(b => b.UseWebRoot(_raiz)).CreateClient();

    [Theory]
    [InlineData("/")]
    [InlineData("/tablero")]
    [InlineData("/index.html")]
    [InlineData("/ngsw.json")]
    [InlineData("/ngsw-worker.js")]
    [InlineData("/manifest.webmanifest")]
    public async Task LoQueDiceLaVersion_VaSinCache(string ruta)
    {
        using var fabrica = new FabricaApi();
        using var cliente = Cliente(fabrica);

        var respuesta = await cliente.GetAsync(ruta, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.True(respuesta.Headers.CacheControl?.NoCache, $"{ruta} debería ir con no-cache");
    }

    [Fact]
    public async Task EnLaDemo_LaRaizDaIndexSinCache_YUnaRutaDeLaApiQueNoExisteDa404()
    {
        using var fabrica = new FabricaApi("Demo");
        using var cliente = Cliente(fabrica);

        var raiz = await cliente.GetAsync("/", TestContext.Current.CancellationToken);
        var noExiste = await cliente.GetAsync("/api/no-existe", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, raiz.StatusCode);
        Assert.Equal("<!doctype html><title>RadarEmpleo</title>", await raiz.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(raiz.Headers.CacheControl?.NoCache, "index.html debería ir con no-cache");
        Assert.Equal(HttpStatusCode.NotFound, noExiste.StatusCode);
        Assert.NotEqual("text/html", noExiste.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task UnArchivoConHash_SeQuedaComoEstaba()
    {
        using var fabrica = new FabricaApi();
        using var cliente = Cliente(fabrica);

        var respuesta = await cliente.GetAsync("/main-ABC123.js", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Null(respuesta.Headers.CacheControl);
    }

    [Fact]
    public async Task ElManifiestoYElWorker_SalenConSuTipo_YConLaPoliticaDeSiempre()
    {
        using var fabrica = new FabricaApi();
        using var cliente = Cliente(fabrica);

        var manifiesto = await cliente.GetAsync("/manifest.webmanifest", TestContext.Current.CancellationToken);
        var worker = await cliente.GetAsync("/ngsw-worker.js", TestContext.Current.CancellationToken);

        Assert.Equal("application/manifest+json", manifiesto.Content.Headers.ContentType?.MediaType);
        Assert.Equal("text/javascript", worker.Content.Headers.ContentType?.MediaType);
        // default-src 'self' cubre worker-src y manifest-src: no hace falta tocar la política
        Assert.Equal(CabecerasSeguridad.PoliticaContenido, manifiesto.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal(CabecerasSeguridad.PoliticaContenido, worker.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Contains("default-src 'self'", CabecerasSeguridad.PoliticaContenido);
    }

    [Fact]
    public async Task PorElRemotoSinToken_LaWebCarga_YLaApiDa401()
    {
        using var fabrica = new FabricaApi(canal: CanalPeticion.Remoto, movilVinculado: false);
        using var cliente = Cliente(fabrica);

        Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync("/ngsw-worker.js", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync("/manifest.webmanifest", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync("/vincular", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetAsync("/api/candidaturas", TestContext.Current.CancellationToken)).StatusCode);
    }

}
