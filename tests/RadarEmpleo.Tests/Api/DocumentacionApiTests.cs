using System.Net;
using Microsoft.AspNetCore.Hosting;
using RadarEmpleo.Api.Seguridad;

namespace RadarEmpleo.Tests.Api;

/// <summary>La documentación de la API (OpenAPI y Scalar) solo se sirve en Development y por el endpoint «Local».</summary>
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

        Assert.Equal(esperado, (await http.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(esperado, (await http.GetAsync("/scalar/", TestContext.Current.CancellationToken)).StatusCode);
        // El resto de la API no cambia con el entorno.
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health", TestContext.Current.CancellationToken)).StatusCode);
    }

    /// <summary>«dotnet run» arranca en Development: por el móvil (o sin saber el canal) tampoco se enseñan.</summary>
    [Theory]
    [InlineData(CanalPeticion.Remoto)]
    [InlineData(CanalPeticion.Desconocido)]
    public async Task OpenApiYScalar_EnDevelopmentPorElRemoto_Dan404(CanalPeticion canal)
    {
        using var fabrica = new FabricaApi(canal: canal);
        using var http = fabrica.CreateClient();

        foreach (var url in new[] { "/openapi/v1.json", "/OPENAPI/v1.json", "/scalar", "/scalar/", "/scalar/v1" })
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(url, TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health", TestContext.Current.CancellationToken)).StatusCode);
    }
}
