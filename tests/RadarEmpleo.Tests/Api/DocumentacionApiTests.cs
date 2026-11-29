using System.Net;
using Microsoft.AspNetCore.Hosting;

namespace RadarEmpleo.Tests.Api;

/// <summary>La documentación de la API (OpenAPI y Scalar) solo se sirve en Development.</summary>
public sealed class DocumentacionApiTests
{
    [Theory]
    [InlineData("Development", HttpStatusCode.OK)]
    [InlineData("Production", HttpStatusCode.NotFound)]
    public async Task OpenApiYScalar_SoloEnDevelopment(string entorno, HttpStatusCode esperado)
    {
        using var fabrica = new FabricaApi();
        using var conEntorno = fabrica.WithWebHostBuilder(b => b.UseEnvironment(entorno));
        using var http = conEntorno.CreateClient();

        Assert.Equal(esperado, (await http.GetAsync("/openapi/v1.json")).StatusCode);
        Assert.Equal(esperado, (await http.GetAsync("/scalar/")).StatusCode);
        // El resto de la API no cambia con el entorno.
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health")).StatusCode);
    }
}
