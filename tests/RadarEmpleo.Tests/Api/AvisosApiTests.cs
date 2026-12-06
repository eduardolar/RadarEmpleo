using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Avisos;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// «Avisos en este móvil» por la API (F12): solo un móvil vinculado se suscribe, se da de baja y lee la clave pública; desde
/// el PC y en la demo, 403 sin guardar nada; al desvincular el móvil, su suscripción se borra. Siempre con el emisor falso.
/// </summary>
public sealed class AvisosApiTests
{
    private const string Url = "/api/movil/avisos";
    private const string Endpoint = "https://fcm.googleapis.com/fcm/send/movil-de-prueba";

    private static readonly object Suscripcion = new { endpoint = Endpoint, expirationTime = (object?)null, keys = new { p256dh = ReglasAvisosTests.P256dh, auth = ReglasAvisosTests.Auth } };

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static async Task<List<SuscripcionAviso>> SuscripcionesAsync(FabricaApi fabrica)
    {
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await db.SuscripcionesAviso.AsNoTracking().ToListAsync();
    }

    private static async Task Es403(HttpResponseMessage respuesta, string mensaje)
    {
        Assert.Equal(HttpStatusCode.Forbidden, respuesta.StatusCode);
        var cuerpo = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(mensaje, cuerpo.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task DesdeElMovil_LeeLaClave_SeSuscribe_YSeDaDeBaja()
    {
        using var fabrica = new FabricaApi(canal: CanalPeticion.Remoto);
        using var http = fabrica.CreateClient();

        var clave = await http.GetFromJsonAsync<JsonElement>($"{Url}/clave", _ct);
        Assert.Equal(EmisorAvisosFalso.ClaveDePrueba, clave.GetProperty("clavePublica").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await http.PostAsJsonAsync(Url, Suscripcion, _ct)).StatusCode);
        var guardada = Assert.Single(await SuscripcionesAsync(fabrica));
        Assert.Equal((Endpoint, ReglasAvisosTests.P256dh, ReglasAvisosTests.Auth), (guardada.Endpoint, guardada.P256dh, guardada.Auth));

        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync(Url, _ct)).StatusCode);
        Assert.Empty(await SuscripcionesAsync(fabrica));
    }

    [Fact]
    public async Task DesdeElMovil_UnaDireccionQueNoEsDeUnNavegador_Da400_SinGuardarNada()
    {
        using var fabrica = new FabricaApi(canal: CanalPeticion.Remoto);
        using var http = fabrica.CreateClient();

        var respuesta = await http.PostAsJsonAsync(Url,
            new { endpoint = "http://127.0.0.1:5180/api/candidaturas", keys = new { p256dh = ReglasAvisosTests.P256dh, auth = ReglasAvisosTests.Auth } }, _ct);

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var cuerpo = await respuesta.Content.ReadFromJsonAsync<JsonElement>(_ct);
        Assert.Equal([ReglasAvisos.MensajeEndpoint], cuerpo.GetProperty("errors").GetProperty("endpoint").EnumerateArray().Select(e => e.GetString()));
        Assert.Empty(await SuscripcionesAsync(fabrica));
    }

    [Fact]
    public async Task DesdeElPc_Da403_SinGuardarNada()
    {
        using var fabrica = new FabricaApi(canal: CanalPeticion.Local);
        using var http = fabrica.CreateClient();

        await Es403(await http.GetAsync($"{Url}/clave", _ct), MensajesAvisos.SoloMovil);
        await Es403(await http.PostAsJsonAsync(Url, Suscripcion, _ct), MensajesAvisos.SoloMovil);
        await Es403(await http.DeleteAsync(Url, _ct), MensajesAvisos.SoloMovil);
        Assert.Empty(await SuscripcionesAsync(fabrica));
    }

    [Fact]
    public async Task EnLaDemo_TodoApagado()
    {
        using var fabrica = new FabricaApi("Demo", canal: CanalPeticion.Publico);
        using var http = fabrica.CreateClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync($"{Url}/clave", _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync(Url, Suscripcion, _ct)).StatusCode);
        Assert.IsType<EmisorAvisosApagado>(fabrica.Services.GetRequiredService<IEmisorAvisos>());
        Assert.DoesNotContain(fabrica.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>(), s => s is ResumenDiarioAvisos);
        Assert.Empty(await SuscripcionesAsync(fabrica));
    }

    [Fact]
    public async Task AlDesvincularEsteMovil_SuSuscripcionSeBorra()
    {
        using var fabrica = new FabricaApi(canal: CanalPeticion.Remoto);
        using var http = fabrica.CreateClient();
        Assert.Equal(HttpStatusCode.NoContent, (await http.PostAsJsonAsync(Url, Suscripcion, _ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync("/api/movil/yo", _ct)).StatusCode);

        Assert.Empty(await SuscripcionesAsync(fabrica));
    }
}
