using System.Net;
using RadarEmpleo.Api.Seguridad;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// Todas las respuestas de la API llevan la política de contenido que no deja pedir imágenes de fuera (la misma que el
/// <c>index.html</c> del front). El archivo de un documento conserva la suya: está en <see cref="DocumentosApiTests"/>.
/// </summary>
public sealed class CabecerasSeguridadApiTests
{
    [Theory]
    [InlineData("/health", HttpStatusCode.OK)]
    [InlineData("/api/sistema/info", HttpStatusCode.OK)]
    [InlineData("/api/candidaturas/999999", HttpStatusCode.NotFound)]
    [InlineData("/no-existe", HttpStatusCode.NotFound)]
    public async Task TodasLasRespuestas_SoloDejanImagenesPropias(string url, HttpStatusCode codigo)
    {
        using var fabrica = new FabricaApi();
        using var http = fabrica.CreateClient();

        var respuesta = await http.GetAsync(url);

        Assert.Equal(codigo, respuesta.StatusCode);
        Assert.Equal("img-src 'self' data:", CabecerasSeguridad.PoliticaContenido);
        Assert.Equal([CabecerasSeguridad.PoliticaContenido], respuesta.Headers.GetValues("Content-Security-Policy"));
    }
}
