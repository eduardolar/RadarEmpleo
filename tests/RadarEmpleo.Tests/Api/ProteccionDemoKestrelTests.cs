using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// El tope del cuerpo de la demo (F13, PR 9) con Kestrel de verdad: un cuerpo por trozos (sin <c>Content-Length</c>) no
/// puede pasar de <see cref="ProteccionDemo.MaximoCuerpoBytes"/> aunque el endpoint tenga un <c>[RequestSizeLimit]</c>
/// mayor (el de 1 MB del texto de la oferta). Y el <see cref="ProteccionDemo.TopeFijo"/> por sí solo.
/// </summary>
public sealed class ProteccionDemoKestrelTests : IDisposable
{
    private readonly int _puerto = CanalKestrelTests.PuertoLibre();
    private readonly FabricaApi _fabrica;

    public ProteccionDemoKestrelTests()
    {
        _fabrica = new FabricaApi("Demo", canal: null, configuracion: new Dictionary<string, string?>
        {
            ["Kestrel:Endpoints:Publico:Url"] = $"http://localhost:{_puerto}",
            ["AllowedHosts"] = "localhost"
        });
        _fabrica.UseKestrel();
        _fabrica.StartServer();
    }

    public void Dispose() => _fabrica.Dispose();

    private HttpClient Cliente() =>
        new(new SocketsHttpHandler { Expect100ContinueTimeout = TimeSpan.FromSeconds(30) }) { BaseAddress = new Uri($"http://localhost:{_puerto}") };

    /// <summary>Un PUT del texto de la oferta por trozos, sin <c>Content-Length</c>.</summary>
    private static HttpRequestMessage TextoOfertaPorTrozos(int id, string version, int caracteres)
    {
        var cuerpo = JsonSerializer.Serialize(new { textoOferta = new string('a', caracteres), fechaUltimoCambioLeida = version });
        var peticion = new HttpRequestMessage(HttpMethod.Put, $"/api/candidaturas/{id}/texto-oferta")
        {
            Content = new StringContent(cuerpo, Encoding.UTF8, "application/json")
        };
        peticion.Headers.TransferEncodingChunked = true;
        return peticion;
    }

    [Fact]
    public async Task EnDemo_UnTextoDeOfertaDe100KbPorTrozos_Da413_SinGuardarNada()
    {
        using var http = Cliente();
        var creada = await http.PostAsJsonAsync("/api/candidaturas",
            new GuardarCandidaturaRequest("Acme Software S.L.", "Desarrollador .NET"), FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, creada.StatusCode);
        var ficha = await creada.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        var id = ficha.GetProperty("id").GetInt32();
        var version = ficha.GetProperty("fechaUltimoCambio").GetString()!;

        using var peticion = TextoOfertaPorTrozos(id, version, 100 * 1024);
        var respuesta = await http.SendAsync(peticion, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, respuesta.StatusCode);
        Assert.Equal(ProteccionDemo.MensajeCuerpoGrande,
            (await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("detail").GetString());
        using var otro = Cliente();
        var despues = await otro.GetFromJsonAsync<JsonElement>($"/api/candidaturas/{id}", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((JsonValueKind.Null, version),
            (despues.GetProperty("textoOferta").ValueKind, despues.GetProperty("fechaUltimoCambio").GetString()));
    }

    /// <summary>Por debajo del tope, el mismo envío por trozos llega al endpoint (que lo rechaza por largo, no por tamaño).</summary>
    [Fact]
    public async Task EnDemo_UnTextoDeOfertaDe30KbPorTrozos_LlegaAlEndpoint()
    {
        using var http = Cliente();
        var creada = await http.PostAsJsonAsync("/api/candidaturas",
            new GuardarCandidaturaRequest("Acme Software S.L.", "Desarrollador .NET"), FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken);
        var ficha = await creada.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);

        using var peticion = TextoOfertaPorTrozos(ficha.GetProperty("id").GetInt32(), ficha.GetProperty("fechaUltimoCambio").GetString()!, 30 * 1024);
        var respuesta = await http.SendAsync(peticion, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    /// <summary>Una característica de tope de mentira: guarda lo que le ponen.</summary>
    private sealed class TopeDePrueba : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly { get; set; }
        public long? MaxRequestBodySize { get; set; } = ProteccionDemo.MaximoCuerpoBytes;
    }

    [Theory]
    [InlineData(1_048_576L, ProteccionDemo.MaximoCuerpoBytes)]
    [InlineData(ProteccionDemo.MaximoCuerpoBytes + 1, ProteccionDemo.MaximoCuerpoBytes)]
    [InlineData(null, ProteccionDemo.MaximoCuerpoBytes)]
    [InlineData(ProteccionDemo.MaximoCuerpoBytes, ProteccionDemo.MaximoCuerpoBytes)]
    [InlineData(1024L, 1024L)]
    [InlineData(0L, 0L)]
    public void TopeFijo_DejaBajarElTopePeroNoSubirlo(long? pedido, long esperado)
    {
        var original = new TopeDePrueba();
        var tope = new ProteccionDemo.TopeFijo(original);

        tope.MaxRequestBodySize = pedido;

        Assert.Equal(esperado, original.MaxRequestBodySize);
        Assert.Equal(esperado, tope.MaxRequestBodySize);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TopeFijo_DiceSiEsDeSoloLecturaComoElOriginal(bool soloLectura) =>
        Assert.Equal(soloLectura, new ProteccionDemo.TopeFijo(new TopeDePrueba { IsReadOnly = soloLectura }).IsReadOnly);
}
