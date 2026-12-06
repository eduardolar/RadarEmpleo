using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RadarEmpleo.Api.Controllers;
using RadarEmpleo.Api.Errores;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// <c>PUT /api/candidaturas/{id}/texto-oferta</c> por HTTP contra la API real: guarda el texto de la oferta pegado en la
/// ficha con la versión que se leyó, como el <c>PUT</c> de la ficha. Cada test estrena API y BD. Datos inventados.
/// </summary>
public sealed class TextoOfertaApiTests : IDisposable
{
    private readonly FabricaApi _fabrica = new();
    private readonly HttpClient _http;

    public TextoOfertaApiTests() => _http = _fabrica.CreateClient();

    public void Dispose()
    {
        _http.Dispose();
        _fabrica.Dispose();
    }

    private async Task<(int Id, string Version)> CrearAsync()
    {
        var respuesta = await _http.PostAsJsonAsync("/api/candidaturas",
            new GuardarCandidaturaRequest("Acme Software S.L.", "Desarrollador .NET", Enlace: "https://www.linkedin.com/jobs/view/1000000001"), FabricaApi.Json);
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        var ficha = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        return (ficha.GetProperty("id").GetInt32(), ficha.GetProperty("fechaUltimoCambio").GetString()!);
    }

    private Task<HttpResponseMessage> GuardarAsync(int id, string? texto, string? version) =>
        _http.PutAsJsonAsync($"/api/candidaturas/{id}/texto-oferta", new { textoOferta = texto, fechaUltimoCambioLeida = version });

    private async Task<JsonElement> FichaAsync(int id) => await _http.GetFromJsonAsync<JsonElement>($"/api/candidaturas/{id}");

    private static readonly DateTime Ahora = new(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);

    /// <summary>Un AnalizarEncaje de la candidatura <paramref name="id"/> con este <c>ResultadoJson</c>; si no <paramref name="ok"/>, fallido.</summary>
    private async Task AnalisisAsync(int id, string? resultado, bool ok = true)
    {
        await using var db = await _fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var analisis = EjecucionAgente.Nueva(TareaAgente.AnalizarEncaje, "{}", 0.5m, 300, null, Ahora, id);
        analisis.Empezar(Ahora, null, null);
        if (ok) analisis.Terminar(Ahora, 0m, 0, null, "Analizada.", resultado, null, null);
        else analisis.Fallar(Ahora, "Falló.");
        db.EjecucionesAgente.Add(analisis);
        await db.SaveChangesAsync();
    }

    private static string Analisis(bool leida) =>
        $$"""{"estadoOferta":"Abierta","motivoOferta":"x","ofertaLeida":{{(leida ? "true" : "false")}},"encaje":"Alto","pega":"p","analisis":"a"}""";

    private async Task<JsonValueKind> OfertaLeidaAsync(int id) => (await FichaAsync(id)).GetProperty("ofertaLeida").ValueKind;

    [Fact]
    public async Task OfertaLeida_ConSoloUnAnalisisFallido_Null()
    {
        var (id, _) = await CrearAsync();
        await AnalisisAsync(id, null, ok: false);

        Assert.Equal(JsonValueKind.Null, await OfertaLeidaAsync(id));
    }

    [Fact]
    public async Task OfertaLeida_EsLaDelUltimoAnalisisQueTerminoBienDeEsaCandidatura()
    {
        var (id, _) = await CrearAsync();
        var (otra, _) = await CrearAsync();

        await AnalisisAsync(id, Analisis(leida: false));
        Assert.Equal(JsonValueKind.False, await OfertaLeidaAsync(id));

        await AnalisisAsync(id, Analisis(leida: true));
        await AnalisisAsync(id, null, ok: false);
        await AnalisisAsync(otra, Analisis(leida: false));
        Assert.Equal(JsonValueKind.True, await OfertaLeidaAsync(id));
        Assert.Equal(JsonValueKind.False, await OfertaLeidaAsync(otra));
    }

    [Fact]
    public async Task OfertaLeida_UnAnalisisSinEseDato_Null()
    {
        var (id, _) = await CrearAsync();
        await AnalisisAsync(id, Analisis(leida: true));
        await AnalisisAsync(id, """{"estadoOferta":"Abierta","motivoOferta":"x","resumen":"Encaje alto."}""");

        Assert.Equal(JsonValueKind.Null, await OfertaLeidaAsync(id));
    }

    [Theory]
    [InlineData("""{"estadoOferta":"Cerrada","motivoOferta":"404","ofertaLeida":false}""")]
    [InlineData("""{"estadoOferta":"Cerrada","motivoOferta":"Dice que ya no admite candidaturas.","ofertaLeida":true}""")]
    [InlineData("""{"estadoOferta":"NoSeSabe","motivoOferta":"x","ofertaLeida":false}""")]
    public async Task OfertaLeida_SiElUltimoNoLlegoAAnalizar_Null(string resultado)
    {
        var (id, _) = await CrearAsync();
        await AnalisisAsync(id, Analisis(leida: false));
        await AnalisisAsync(id, resultado);

        Assert.Equal(JsonValueKind.Null, await OfertaLeidaAsync(id));
    }

    [Fact]
    public async Task OfertaLeida_TambienVieneAlGuardarElTextoPegado()
    {
        var (id, _) = await CrearAsync();
        await AnalisisAsync(id, Analisis(leida: false));
        var version = (await FichaAsync(id)).GetProperty("fechaUltimoCambio").GetString();

        var respuesta = await GuardarAsync(id, "Buscamos SQL.", version);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal(JsonValueKind.False, (await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("ofertaLeida").ValueKind);
    }

    [Fact]
    public async Task ConLaVersion_LoGuardaNormalizadoYLaFichaLoTrae()
    {
        var (id, version) = await CrearAsync();

        var respuesta = await GuardarAsync(id, "  Buscamos SQL.\r\n\r\n\r\nHíbrido.  ", version);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var guardada = await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Buscamos SQL.\n\nHíbrido.", guardada.GetProperty("textoOferta").GetString());
        Assert.NotEqual(version, guardada.GetProperty("fechaUltimoCambio").GetString());
        var ficha = await FichaAsync(id);
        Assert.Equal("Buscamos SQL.\n\nHíbrido.", ficha.GetProperty("textoOferta").GetString());
        Assert.Equal(guardada.GetProperty("fechaUltimoCambio").GetString(), ficha.GetProperty("fechaUltimoCambio").GetString());
    }

    [Fact]
    public async Task UnaFichaSinTextoPegado_LoTraeANull()
    {
        var (id, _) = await CrearAsync();

        Assert.Equal(JsonValueKind.Null, (await FichaAsync(id)).GetProperty("textoOferta").ValueKind);
    }

    [Fact]
    public async Task SinVersion_Da400YNoGuardaNada()
    {
        var (id, version) = await CrearAsync();

        var respuesta = await GuardarAsync(id, "Buscamos SQL.", null);

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var problema = await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(CandidaturasController.MensajeFaltaVersion, problema.GetProperty("errors").GetProperty("fechaUltimoCambioLeida")[0].GetString());
        var ficha = await FichaAsync(id);
        Assert.Equal((JsonValueKind.Null, version), (ficha.GetProperty("textoOferta").ValueKind, ficha.GetProperty("fechaUltimoCambio").GetString()));
    }

    [Fact]
    public async Task DemasiadoLargo_Da400ConElCampoYNoGuardaNada()
    {
        var (id, version) = await CrearAsync();

        var respuesta = await GuardarAsync(id, new string('a', 20_001), version);

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var problema = await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("El texto es demasiado largo: pega solo el anuncio, sin el resto de la página (máximo 20 000 caracteres).",
            problema.GetProperty("errors").GetProperty("textoOferta")[0].GetString());
        var ficha = await FichaAsync(id);
        Assert.Equal((JsonValueKind.Null, version), (ficha.GetProperty("textoOferta").ValueKind, ficha.GetProperty("fechaUltimoCambio").GetString()));
    }

    /// <summary>
    /// El tope de 1 MB del cuerpo lo aplica Kestrel (413); el servidor de pruebas no lo aplica, así que se comprueba que el
    /// endpoint lo declara.
    /// </summary>
    [Fact]
    public void ElEndpoint_LimitaElCuerpoAUnMega()
    {
        var limite = typeof(CandidaturasController).GetMethod(nameof(CandidaturasController.GuardarTextoOferta))!
            .GetCustomAttributes(inherit: false).OfType<IRequestSizeLimitMetadata>().Single();

        Assert.Equal(1_048_576, limite.MaxRequestBodySize);
    }

    [Fact]
    public async Task Vacio_BorraElTexto()
    {
        var (id, version) = await CrearAsync();
        var guardada = await (await GuardarAsync(id, "Buscamos SQL.", version)).Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);

        var respuesta = await GuardarAsync(id, "  \n ", guardada.GetProperty("fechaUltimoCambio").GetString());

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("textoOferta").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await FichaAsync(id)).GetProperty("textoOferta").ValueKind);
    }

    [Fact]
    public async Task ConUnaVersionVieja_Da409YNoGuardaNada()
    {
        var (id, version) = await CrearAsync();
        Assert.Equal(HttpStatusCode.OK, (await GuardarAsync(id, "Primera pestaña.", version)).StatusCode);

        var respuesta = await GuardarAsync(id, "Segunda pestaña.", version);

        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        Assert.Equal(ManejadorExcepciones.MensajeCambiadaEnOtraPestana,
            (await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("detail").GetString());
        Assert.Equal("Primera pestaña.", (await FichaAsync(id)).GetProperty("textoOferta").GetString());
    }

    [Fact]
    public async Task UnaCandidaturaQueNoExiste_Da404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await GuardarAsync(999, "Buscamos SQL.", "2026-12-04T10:00:00Z")).StatusCode);
    }

    [Fact]
    public async Task SinCuerpoJson_Da415()
    {
        var (id, _) = await CrearAsync();

        var respuesta = await _http.PutAsync($"/api/candidaturas/{id}/texto-oferta", new StringContent("texto", System.Text.Encoding.UTF8, "text/plain"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, respuesta.StatusCode);
    }
}
