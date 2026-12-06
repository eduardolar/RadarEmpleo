using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Demo;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// Lo que impide llenar la demo hasta el siguiente resembrado: topes de filas (409), un limitador aparte para las
/// escrituras (429; las lecturas no cuentan), el radar sin escribir y la BD compactada al resembrar. En Local, nada.
/// </summary>
public sealed class TopesDemoApiTests
{
    /// <summary>Las claves de más, con el limitador de escrituras holgado salvo que el test diga otra cosa.</summary>
    private static Dictionary<string, string?> Config(params (string Clave, int Valor)[] claves)
    {
        var configuracion = new Dictionary<string, string?> { ["Demo:EscriturasPorMinuto"] = "1000" };
        foreach (var (clave, valor) in claves) configuracion[clave] = valor.ToString();
        return configuracion;
    }

    private static Task<HttpResponseMessage> CrearAsync(HttpClient cliente, string puesto = "Puesto inventado", string empresa = "Empresa Inventada") =>
        cliente.PostAsJsonAsync("/api/candidaturas", new GuardarCandidaturaRequest(empresa, puesto), FabricaApi.Json);

    private static async Task<int> CrearIdAsync(HttpClient cliente, string empresa = "Empresa Inventada")
    {
        var respuesta = await CrearAsync(cliente, empresa: empresa);
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        return (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    /// <summary>PUT de la candidatura con otra empresa, con la versión que tiene ahora.</summary>
    private static async Task<HttpResponseMessage> CambiarEmpresaAsync(HttpClient cliente, int id, string empresa)
    {
        var ficha = await cliente.GetFromJsonAsync<JsonElement>($"/api/candidaturas/{id}");
        return await cliente.PutAsJsonAsync($"/api/candidaturas/{id}", new GuardarCandidaturaRequest(empresa, "Puesto inventado",
            FechaUltimoCambioLeida: ficha.GetProperty("fechaUltimoCambio").GetDateTime()), FabricaApi.Json);
    }

    private static Task<HttpResponseMessage> RecordatorioAsync(HttpClient cliente, string ruta) =>
        cliente.PostAsJsonAsync(ruta, new GuardarRecordatorioRequest(TipoRecordatorio.Otro, "Llamar a la empresa inventada",
            DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3)), FabricaApi.Json);

    private static async Task<T> EnLaBdAsync<T>(FabricaApi fabrica, Func<AppDbContext, Task<T>> consulta)
    {
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await consulta(db);
    }

    private static async Task AssertTopeAsync(HttpResponseMessage respuesta, int tope, string que)
    {
        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        var problema = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(LimitesDemo.MensajeTope(tope, que), problema.GetProperty("detail").GetString());
        Assert.Equal(LimitesDemo.CodigoTope, problema.GetProperty("codigo").GetString());
    }

    [Fact]
    public void ElMensajeDelTope_EsElDeLaDemo() =>
        Assert.Equal("La demo admite como mucho 200 candidaturas; se vacía cada hora.", LimitesDemo.MensajeTope(200, "candidaturas"));

    [Fact]
    public async Task EnDemo_PasarElTopeDeCandidaturas_Da409_SinCrearla()
    {
        const int tope = 40;
        using var fabrica = new FabricaApi("Demo", configuracion: Config(("Demo:Topes:Candidaturas", tope)));
        using var cliente = fabrica.CreateClient();
        var sembradas = await EnLaBdAsync(fabrica, db => db.Candidaturas.CountAsync());
        Assert.InRange(sembradas, 1, tope - 1);

        for (var i = sembradas; i < tope; i++)
            Assert.Equal(HttpStatusCode.Created, (await CrearAsync(cliente, $"Puesto {i}")).StatusCode);

        await AssertTopeAsync(await CrearAsync(cliente, "Uno de más"), tope, "candidaturas");
        Assert.Equal(tope, await EnLaBdAsync(fabrica, db => db.Candidaturas.CountAsync()));
        Assert.False(await EnLaBdAsync(fabrica, db => db.Candidaturas.AnyAsync(c => c.Puesto == "Uno de más")));
    }

    [Fact]
    public async Task EnDemo_PasarLosTopesPorCandidatura_Da409_SinGuardarNada()
    {
        using var fabrica = new FabricaApi("Demo", configuracion: Config(("Demo:Topes:NotasPorCandidatura", 2),
            ("Demo:Topes:RecordatoriosPorCandidatura", 2), ("Demo:Topes:CambiosEstadoPorCandidatura", 3)));
        using var cliente = fabrica.CreateClient();
        var id = await CrearIdAsync(cliente);

        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.Created, (await cliente.PostAsJsonAsync($"/api/candidaturas/{id}/notas", new CrearNotaRequest($"Nota {i}"), cancellationToken: TestContext.Current.CancellationToken)).StatusCode);
            Assert.Equal(HttpStatusCode.Created, (await RecordatorioAsync(cliente, $"/api/candidaturas/{id}/recordatorios")).StatusCode);
        }
        await AssertTopeAsync(await cliente.PostAsJsonAsync($"/api/candidaturas/{id}/notas", new CrearNotaRequest("De más"), cancellationToken: TestContext.Current.CancellationToken), 2, "notas por candidatura");
        await AssertTopeAsync(await RecordatorioAsync(cliente, $"/api/candidaturas/{id}/recordatorios"), 2, "recordatorios por candidatura");

        // El alta ya apunta un cambio (a Detectada): dos más llegan al tope de 3.
        Assert.Equal(1, await EnLaBdAsync(fabrica, db => db.CambiosEstado.CountAsync(c => c.CandidaturaId == id)));
        foreach (var estado in new[] { EstadoCandidatura.Cerrada, EstadoCandidatura.Detectada })
            Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsJsonAsync($"/api/candidaturas/{id}/estado", new CambiarEstadoRequest(estado), FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken)).StatusCode);
        await AssertTopeAsync(await cliente.PostAsJsonAsync($"/api/candidaturas/{id}/estado", new CambiarEstadoRequest(EstadoCandidatura.Cerrada), FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken),
            3, "cambios de estado por candidatura");
        // Una transición que no vale da su propio 409, aunque se haya llegado al tope.
        var mismoEstado = await cliente.PostAsJsonAsync($"/api/candidaturas/{id}/estado", new CambiarEstadoRequest(EstadoCandidatura.Detectada), FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, mismoEstado.StatusCode);
        Assert.Equal("La candidatura ya está en «Detectada».", (await mismoEstado.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("detail").GetString());

        Assert.Equal((2, 2, 3, EstadoCandidatura.Detectada), await EnLaBdAsync(fabrica, async db => (
            await db.Notas.CountAsync(n => n.CandidaturaId == id),
            await db.Recordatorios.CountAsync(r => r.CandidaturaId == id),
            await db.CambiosEstado.CountAsync(c => c.CandidaturaId == id),
            (await db.Candidaturas.SingleAsync(c => c.Id == id)).Estado)));
    }

    [Fact]
    public async Task EnDemo_PasarElTopeDeRecordatoriosSueltos_Da409()
    {
        const int tope = 6;
        using var fabrica = new FabricaApi("Demo", configuracion: Config(("Demo:Topes:RecordatoriosSueltos", tope)));
        using var cliente = fabrica.CreateClient();
        var sembrados = await EnLaBdAsync(fabrica, db => db.Recordatorios.CountAsync(r => r.CandidaturaId == null));
        Assert.InRange(sembrados, 0, tope - 1);

        for (var i = sembrados; i < tope; i++)
            Assert.Equal(HttpStatusCode.Created, (await RecordatorioAsync(cliente, "/api/recordatorios")).StatusCode);

        await AssertTopeAsync(await RecordatorioAsync(cliente, "/api/recordatorios"), tope, "recordatorios sin candidatura");
        Assert.Equal(tope, await EnLaBdAsync(fabrica, db => db.Recordatorios.CountAsync(r => r.CandidaturaId == null)));
    }

    [Fact]
    public async Task EnDemo_PasarElTopeDeEmpresas_Da409_YLasQueSeQuedanSinCandidaturaSeBorranAlLlegar()
    {
        const int tope = 40;
        using var fabrica = new FabricaApi("Demo", configuracion: Config(("Demo:Topes:Empresas", tope)));
        using var cliente = fabrica.CreateClient();
        var sembradas = await EnLaBdAsync(fabrica, db => db.Empresas.CountAsync());
        Assert.InRange(sembradas, 1, tope - 2);
        var ids = new List<int>();
        for (var i = sembradas; i < tope; i++) ids.Add(await CrearIdAsync(cliente, $"Empresa Inventada {i}"));
        var editada = ids[^1];

        await AssertTopeAsync(await CrearAsync(cliente, empresa: "Empresa Nueva"), tope, "empresas");
        // Editar con otro nombre también crea una empresa: tampoco cabe, y la candidatura no cambia.
        await AssertTopeAsync(await CambiarEmpresaAsync(cliente, editada, "Otra Empresa Nueva"), tope, "empresas");
        Assert.Equal(HttpStatusCode.Created, (await CrearAsync(cliente, empresa: $"Empresa Inventada {sembradas}")).StatusCode);

        // La editada se pasa a una empresa que ya existe: la suya se queda sin candidaturas y se borra al necesitar sitio.
        Assert.Equal(HttpStatusCode.OK, (await CambiarEmpresaAsync(cliente, editada, $"Empresa Inventada {sembradas}")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await CrearAsync(cliente, empresa: "Empresa Nueva")).StatusCode);

        var nombres = await EnLaBdAsync(fabrica, db => db.Empresas.Select(e => e.Nombre).ToListAsync());
        Assert.Equal(tope, nombres.Count);
        Assert.DoesNotContain($"Empresa Inventada {tope - 1}", nombres);
        Assert.DoesNotContain("Otra Empresa Nueva", nombres);
        Assert.Contains("Empresa Nueva", nombres);
    }

    [Fact]
    public async Task EnLocal_NoHayTopes()
    {
        using var fabrica = new FabricaApi(configuracion: Config(("Demo:Topes:Candidaturas", 1), ("Demo:Topes:Empresas", 1),
            ("Demo:Topes:NotasPorCandidatura", 1), ("Demo:Topes:RecordatoriosPorCandidatura", 1), ("Demo:Topes:RecordatoriosSueltos", 1),
            ("Demo:Topes:CambiosEstadoPorCandidatura", 1)));
        using var cliente = fabrica.CreateClient();

        var id = await CrearIdAsync(cliente, "Empresa Inventada Uno");
        await CrearIdAsync(cliente, "Empresa Inventada Dos");
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.Created, (await cliente.PostAsJsonAsync($"/api/candidaturas/{id}/notas", new CrearNotaRequest($"Nota {i}"), cancellationToken: TestContext.Current.CancellationToken)).StatusCode);
            Assert.Equal(HttpStatusCode.Created, (await RecordatorioAsync(cliente, $"/api/candidaturas/{id}/recordatorios")).StatusCode);
            Assert.Equal(HttpStatusCode.Created, (await RecordatorioAsync(cliente, "/api/recordatorios")).StatusCode);
        }
        // El alta ya apuntó un cambio: este es el segundo.
        Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsJsonAsync($"/api/candidaturas/{id}/estado",
            new CambiarEstadoRequest(EstadoCandidatura.Preparada), FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken)).StatusCode);

        Assert.Equal((2, 2, 2, 2, 2, 2), await EnLaBdAsync(fabrica, async db => (
            await db.Candidaturas.CountAsync(), await db.Empresas.CountAsync(), await db.Notas.CountAsync(n => n.CandidaturaId == id),
            await db.Recordatorios.CountAsync(r => r.CandidaturaId == id), await db.Recordatorios.CountAsync(r => r.CandidaturaId == null),
            await db.CambiosEstado.CountAsync(c => c.CandidaturaId == id))));
    }

    /// <summary>Lo que haya en el radar al acabar de sembrar (o nada), para ver que un visitante no lo cambia.</summary>
    private static string?[] Radar(FabricaApi fabrica) =>
        new[] { "candidaturas.md", "envios.md" }.Select(nombre => Path.Combine(fabrica.CarpetaCurriculum, "radar", nombre))
            .Select(ruta => File.Exists(ruta) ? File.ReadAllText(ruta) : null).ToArray();

    [Fact]
    public async Task EnDemo_LosCambiosDeUnVisitante_NoVuelvenAEscribirElRadar()
    {
        using var fabrica = new FabricaApi("Demo");
        using var cliente = fabrica.CreateClient();
        var sembrado = Radar(fabrica);

        var id = await CrearIdAsync(cliente);
        Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsJsonAsync($"/api/candidaturas/{id}/estado",
            new CambiarEstadoRequest(EstadoCandidatura.Preparada), FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await cliente.DeleteAsync($"/api/candidaturas/{id}", TestContext.Current.CancellationToken)).StatusCode);

        Assert.Equal(sembrado, Radar(fabrica));
        // El de los demás (el sembrador) sigue siendo el de verdad.
        Assert.IsType<ExportadorRadarMd>(fabrica.Services.GetRequiredService<IExportadorRadar>());
    }

    [Fact]
    public async Task EnLocal_LosCambios_EscribenElRadar()
    {
        using var fabrica = new FabricaApi();
        using var cliente = fabrica.CreateClient();

        await CrearAsync(cliente, "Puesto del radar");

        Assert.Contains("Puesto del radar", Radar(fabrica)[0]);
    }

    private static HttpRequestMessage Peticion(HttpMethod metodo, string ruta, string ip, object? cuerpo = null)
    {
        var peticion = new HttpRequestMessage(metodo, ruta);
        peticion.Headers.Add("X-Forwarded-For", ip);
        if (cuerpo is not null) peticion.Content = JsonContent.Create(cuerpo, options: FabricaApi.Json);
        return peticion;
    }

    [Fact]
    public async Task EnDemo_LasEscriturasTienenSuLimite_YLasLecturasNoCuentan()
    {
        using var fabrica = new FabricaApi("Demo", configuracion: new Dictionary<string, string?>
        {
            ["Demo:EscriturasPorMinuto"] = "2",
            ["Demo:PeticionesPorMinuto"] = "100"
        });
        using var cliente = fabrica.CreateClient();
        var nueva = new GuardarCandidaturaRequest("Empresa Inventada", "Puesto inventado");
        var antes = await EnLaBdAsync(fabrica, db => db.Candidaturas.CountAsync());

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Peticion(HttpMethod.Get, "/api/candidaturas", "203.0.113.10"), TestContext.Current.CancellationToken)).StatusCode);
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.Created, (await cliente.SendAsync(Peticion(HttpMethod.Post, "/api/candidaturas", "203.0.113.10", nueva), TestContext.Current.CancellationToken)).StatusCode);

        var rechazada = await cliente.SendAsync(Peticion(HttpMethod.Post, "/api/candidaturas", "203.0.113.10", nueva), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.TooManyRequests, rechazada.StatusCode);
        Assert.Equal(ProteccionDemo.MensajeDemasiadas, (await rechazada.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await cliente.SendAsync(Peticion(HttpMethod.Delete, "/api/recordatorios/1", "203.0.113.10"), TestContext.Current.CancellationToken)).StatusCode);
        // Las lecturas de la misma IP siguen, y otra IP tiene su propia cuenta de escrituras.
        Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(Peticion(HttpMethod.Get, "/api/candidaturas", "203.0.113.10"), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await cliente.SendAsync(Peticion(HttpMethod.Post, "/api/candidaturas", "203.0.113.20", nueva), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(antes + 3, await EnLaBdAsync(fabrica, db => db.Candidaturas.CountAsync()));
    }

    [Theory]
    [InlineData("POST", true)]
    [InlineData("put", true)]
    [InlineData("PATCH", true)]
    [InlineData("DELETE", true)]
    [InlineData("GET", false)]
    [InlineData("HEAD", false)]
    [InlineData("OPTIONS", false)]
    public void EsEscritura_SoloLoQueCambiaAlgo(string metodo, bool esperado) =>
        Assert.Equal(esperado, ProteccionDemo.EsEscritura(metodo));

    [Fact]
    public async Task EnDemo_AlResembrar_LaBdVuelveASuTamano()
    {
        using var fabrica = new FabricaApi("Demo");
        var ruta = fabrica.Services.GetRequiredService<IOptions<OpcionesRadar>>().Value.RutaBaseDatosEfectiva();
        // Con el -wal: la BD va en modo WAL y lo último puede estar todavía allí.
        long Tamano() => new[] { ruta, ruta + "-wal" }.Sum(archivo => File.Exists(archivo) ? new FileInfo(archivo).Length : 0);
        var inicial = Tamano();
        var candidaturaId = await EnLaBdAsync(fabrica, db => db.Candidaturas.Select(c => c.Id).FirstAsync());
        await EnLaBdAsync(fabrica, db =>
        {
            db.Notas.AddRange(Enumerable.Range(0, 1000).Select(i =>
                new Nota { CandidaturaId = candidaturaId, Texto = new string('x', 5000), Fecha = DateTime.UtcNow, Origen = Origen.Manual }));
            return db.SaveChangesAsync();
        });
        Assert.True(Tamano() > inicial * 4, "Las notas de relleno tenían que hacer crecer la BD.");

        await fabrica.Services.GetServices<IHostedService>().OfType<ResembradoDemo>().Single().ResembrarAsync(CancellationToken.None);

        var final = Tamano();
        Assert.True(final < inicial * 2, $"La BD sigue en {final} bytes; al arrancar tenía {inicial}.");
        Assert.Equal(0, await EnLaBdAsync(fabrica, db => db.Notas.CountAsync(n => n.Texto.Length == 5000)));
    }
}
