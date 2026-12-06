using System.Net;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RadarEmpleo.Api.Seguridad;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// Todas las respuestas de la API llevan las cabeceras de seguridad: la política de contenido (todo propio, sin marcos
/// de otras webs), <c>nosniff</c>, <c>no-referrer</c> y, solo por HTTPS, <c>Strict-Transport-Security</c>. El archivo
/// de un documento conserva su política: está en <see cref="DocumentosApiTests"/>.
/// </summary>
public sealed class CabecerasSeguridadApiTests
{
    private const string Politica =
        "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; font-src 'self' data:; connect-src 'self'; "
        + "object-src 'none'; base-uri 'self'; frame-ancestors 'none'";

    private static string Cabecera(HttpResponseMessage respuesta, string nombre) =>
        string.Join(",", respuesta.Headers.TryGetValues(nombre, out var valores) ? valores
            : respuesta.Content.Headers.TryGetValues(nombre, out var deContenido) ? deContenido : []);

    [Theory]
    [InlineData("/health", HttpStatusCode.OK)]
    [InlineData("/api/sistema/info", HttpStatusCode.OK)]
    [InlineData("/api/candidaturas/999999", HttpStatusCode.NotFound)]
    [InlineData("/no-existe", HttpStatusCode.NotFound)]
    public async Task TodasLasRespuestas_LlevanLasCabecerasDeSeguridad(string url, HttpStatusCode codigo)
    {
        using var fabrica = new FabricaApi();
        using var http = fabrica.CreateClient();

        var respuesta = await http.GetAsync(url, TestContext.Current.CancellationToken);

        Assert.Equal(codigo, respuesta.StatusCode);
        Assert.Equal(Politica, CabecerasSeguridad.PoliticaContenido);
        Assert.Equal([Politica], respuesta.Headers.GetValues("Content-Security-Policy"));
        Assert.Equal("nosniff", Cabecera(respuesta, "X-Content-Type-Options"));
        Assert.Equal("no-referrer", Cabecera(respuesta, "Referrer-Policy"));
        // Por HTTP (la app en el PC y en el móvil), sin HSTS; y nunca la cabecera «Server».
        Assert.False(respuesta.Headers.Contains("Strict-Transport-Security"));
        Assert.False(respuesta.Headers.Contains("Server"));
    }

    [Fact]
    public async Task PorHttps_LlevaStrictTransportSecurity()
    {
        using var fabrica = new FabricaApi(configuracion: new Dictionary<string, string?> { ["AllowedHosts"] = "radar.ejemplo.es" });
        using var http = fabrica.CreateClient(new() { BaseAddress = new Uri("https://radar.ejemplo.es") });

        var respuesta = await http.GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal("max-age=31536000", Cabecera(respuesta, "Strict-Transport-Security"));
    }

    /// <summary>Como <c>UseHsts</c>: el navegador la guardaría para todos los puertos del PC.</summary>
    [Theory]
    [InlineData("https://localhost")]
    [InlineData("https://LOCALHOST:5190")]
    [InlineData("https://127.0.0.1")]
    [InlineData("https://[::1]:5190")]
    public async Task PorHttpsALocalhost_NoLlevaStrictTransportSecurity(string direccion)
    {
        using var fabrica = new FabricaApi();
        using var http = fabrica.CreateClient(new() { BaseAddress = new Uri(direccion) });

        var respuesta = await http.GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.False(respuesta.Headers.Contains("Strict-Transport-Security"));
        Assert.Equal("no-referrer", Cabecera(respuesta, "Referrer-Policy"));
    }

    [Fact]
    public async Task EnDemo_TrasElProxyConHttps_LlevaStrictTransportSecurity_YSinHttpsNo()
    {
        using var fabrica = new FabricaApi("Demo", configuracion: new Dictionary<string, string?> { ["AllowedHosts"] = "radar-demo.ejemplo.es" });
        using var http = fabrica.CreateClient();

        HttpRequestMessage Salud(string esquema)
        {
            var peticion = new HttpRequestMessage(HttpMethod.Get, "/health");
            peticion.Headers.Host = "radar-demo.ejemplo.es";
            peticion.Headers.Add("X-Forwarded-For", "203.0.113.30");
            peticion.Headers.Add("X-Forwarded-Proto", esquema);
            return peticion;
        }

        var conHttps = await http.SendAsync(Salud("https"), TestContext.Current.CancellationToken);
        var sinHttps = await http.SendAsync(Salud("http"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, conHttps.StatusCode);
        Assert.Equal("max-age=31536000", Cabecera(conHttps, "Strict-Transport-Security"));
        Assert.Equal([Politica], conHttps.Headers.GetValues("Content-Security-Policy"));
        Assert.Equal(HttpStatusCode.OK, sinHttps.StatusCode);
        Assert.False(sinHttps.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task Scalar_LlevaSoloLaPoliticaDeImagenes()
    {
        // Su página trae scripts en línea; fuera de Development da 404, pero la política es la misma.
        using var fabrica = new FabricaApi();
        using var http = fabrica.CreateClient();

        var respuesta = await http.GetAsync("/scalar", TestContext.Current.CancellationToken);

        Assert.Equal(["img-src 'self' data:"], respuesta.Headers.GetValues("Content-Security-Policy"));
        Assert.Equal("nosniff", Cabecera(respuesta, "X-Content-Type-Options"));
    }

    [Fact]
    public void Kestrel_NoMandaLaCabeceraServer()
    {
        using var fabrica = new FabricaApi();

        Assert.False(fabrica.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.AddServerHeader);
    }
}
