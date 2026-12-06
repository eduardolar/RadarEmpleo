using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Tests.Api;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="ColaEjecuciones.EncolarConEntradaAsync"/> con un manejador de prueba (<see cref="IManejadorTareaConEntrada"/>)
/// que no lanza Claude: devuelve la entrada que toma de la cola. BD SQLite y Curriculum temporales; datos inventados.
/// </summary>
public sealed class ColaConEntradaTests : IDisposable
{
    private const string MensajeSinEntrada = "Se ha perdido lo que escribiste (la app se ha reiniciado): pídelo otra vez.";
    private const int CandidaturaQueNoExiste = 999;

    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"radar-entrada-{Guid.NewGuid():N}");
    private readonly RelojFijo _reloj = new(new DateTime(2026, 12, 6, 11, 0, 0, DateTimeKind.Utc));
    private readonly TestDbContextFactory _factory;
    private readonly EjecutorClaudeFalso _claude;
    private readonly ServiceProvider _servicios;
    private readonly GuardiaCola _guardia;
    private readonly ColaEjecuciones _cola;
    private readonly ProcesadorEjecuciones _procesador;

    public ColaConEntradaTests()
    {
        var carpeta = Path.Combine(_raiz, "Curriculum");
        FabricaApi.CopiarDatosEjemplo(carpeta);
        var rutas = new RutasCurriculum(carpeta);
        var opcionesBd = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder { DataSource = Path.Combine(_raiz, "radar.db") }.ToString()).Options;
        using (var db = new AppDbContext(opcionesBd)) db.Database.EnsureCreated();
        _factory = new TestDbContextFactory(opcionesBd);

        var opciones = new OpcionesEjecutor("claude.exe", [], Path.Combine(_raiz, "datos"), 15m, "2.1.185");
        _claude = new EjecutorClaudeFalso(_reloj);
        _guardia = new GuardiaCola(opciones);
        _servicios = new ServiceCollection()
            .AddSingleton(sp => new ColaEjecuciones(_factory, _reloj, rutas, opciones, sp.GetRequiredService<IServiceScopeFactory>(), _guardia))
            .AddScoped<IManejadorTarea>(sp => new ManejadorConEntrada(sp.GetRequiredService<ColaEjecuciones>()))
            .AddScoped<IManejadorTarea>(_ => new ManejadorDeEnvioDePrueba())
            .AddScoped<IManejadorTarea>(_ => new ManejadorDePrueba(ManejadorDePrueba.SinCandidatura))
            .BuildServiceProvider();
        _cola = _servicios.GetRequiredService<ColaEjecuciones>();
        _procesador = new ProcesadorEjecuciones(_factory, _reloj, rutas, opciones, _cola,
            new BloqueoCompartido(rutas, NullLogger<BloqueoCompartido>.Instance), _claude, new LectorCurriculum(rutas),
            _servicios.GetRequiredService<IServiceScopeFactory>(), _guardia, NullLogger<ProcesadorEjecuciones>.Instance);
    }

    public void Dispose()
    {
        _procesador.Dispose();
        _servicios.Dispose();
        _guardia.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_raiz, recursive: true); } catch (IOException) { /* temporal */ }
    }

    /// <summary>Una tarea con entrada sin envío; la tarea es una cualquiera del enum, con la definición de prueba.</summary>
    private sealed class ManejadorConEntrada(ColaEjecuciones cola) : IManejadorTareaConEntrada
    {
        public DefinicionTarea Definicion { get; } = ManejadorDePrueba.SinCandidatura with { Tarea = TareaAgente.MejorarPerfil };

        public Task<bool> ValidarAsync(int? candidaturaId, CancellationToken cancelacion) =>
            throw new InvalidOperationException("La cola no lo llama con una tarea con entrada.");

        public Task<bool> ValidarEntradaAsync(int? candidaturaId, string entrada, CancellationToken cancelacion)
        {
            if (string.IsNullOrWhiteSpace(entrada)) throw new ValidacionException("Escribe algo.", "entrada");
            return Task.FromResult(candidaturaId != CandidaturaQueNoExiste);
        }

        public Task<PreparacionTarea> ConstruirAsync(EjecucionAgente ejecucion, ContextoTarea contexto, CancellationToken cancelacion) =>
            cola.TomarEntrada(ejecucion.Id) is { } entrada
                ? Task.FromResult(PreparacionTarea.Terminada(new ResultadoTarea("Hecho.", JsonSerializer.Serialize(entrada))))
                : Task.FromException<PreparacionTarea>(new ReglaNegocioException(MensajeSinEntrada));

        public Task<ResultadoTarea> AplicarAsync(EjecucionAgente ejecucion, RespuestaClaude respuesta, CancellationToken cancelacion) =>
            throw new InvalidOperationException("No lanza Claude.");
    }

    /// <summary>Una tarea de un envío: sin envío no se puede encolar.</summary>
    private sealed class ManejadorDeEnvioDePrueba : IManejadorTareaDeEnvio
    {
        public DefinicionTarea Definicion { get; } = ManejadorDePrueba.SinCandidatura with { Tarea = TareaAgente.ResponderFormulario };

        public Task<bool> ValidarAsync(int? candidaturaId, CancellationToken cancelacion) => Task.FromResult(false);

        public Task<bool> ValidarEntradaAsync(int? candidaturaId, string entrada, CancellationToken cancelacion) => Task.FromResult(true);

        public Task<int?> ValidarEnvioAsync(int envioId, CancellationToken cancelacion) => Task.FromResult<int?>(null);

        public Task<PreparacionTarea> ConstruirAsync(EjecucionAgente ejecucion, ContextoTarea contexto, CancellationToken cancelacion) =>
            throw new InvalidOperationException("No se encola.");

        public Task<ResultadoTarea> AplicarAsync(EjecucionAgente ejecucion, RespuestaClaude respuesta, CancellationToken cancelacion) =>
            throw new InvalidOperationException("No se encola.");
    }

    private int NuevaCandidatura()
    {
        using var db = _factory.CreateDbContext();
        var empresa = new Empresa { Nombre = "Empresa Ficticia", NombreNormalizado = "empresa ficticia" };
        var candidatura = Candidatura.Nueva(empresa, "Backend .NET", _reloj.AhoraUtc.AddDays(-3), Origen.Manual);
        db.Candidaturas.Add(candidatura);
        db.SaveChanges();
        return candidatura.Id;
    }

    private async Task<EjecucionAgente> LeerAsync(int id)
    {
        await using var db = _factory.CreateDbContext();
        return await db.EjecucionesAgente.AsNoTracking().SingleAsync(e => e.Id == id);
    }

    private async Task<int> ContarAsync()
    {
        await using var db = _factory.CreateDbContext();
        return await db.EjecucionesAgente.CountAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ConCandidatura_LaEncola_YElManejadorTomaLaEntradaUnaSolaVez()
    {
        var candidaturaId = NuevaCandidatura();

        var (encolada, nueva) = (await _cola.EncolarConEntradaAsync(TareaAgente.MejorarPerfil, candidaturaId, null, "Titular inventado",
            TestContext.Current.CancellationToken))!.Value;

        Assert.True(nueva);
        Assert.Equal((candidaturaId, (int?)null, EstadoEjecucion.EnCola, $$"""{"candidaturaId":{{candidaturaId}}}"""),
            (encolada.CandidaturaId, encolada.EnvioId, encolada.Estado, encolada.ParametrosJson));
        Assert.True(await _procesador.ProcesarSiguienteAsync(CancellationToken.None));
        var ejecucion = await LeerAsync(encolada.Id);
        Assert.Equal((EstadoEjecucion.Ok, "\"Titular inventado\"", 0m), (ejecucion.Estado, ejecucion.ResultadoJson, ejecucion.CosteUsd));
        Assert.Null(_cola.TomarEntrada(encolada.Id));
        Assert.Empty(_claude.Peticiones);
    }

    [Fact]
    public async Task SinCandidatura_LosParametrosVanVacios()
    {
        var (encolada, _) = (await _cola.EncolarConEntradaAsync(TareaAgente.MejorarPerfil, null, null, "Algo",
            TestContext.Current.CancellationToken))!.Value;

        Assert.Equal(("{}", (int?)null), (encolada.ParametrosJson, encolada.CandidaturaId));
        Assert.Equal("Algo", _cola.TomarEntrada(encolada.Id));
    }

    [Fact]
    public async Task ConUnaEnMarcha_DevuelveEsa_SinCambiarSuEntrada()
    {
        var candidaturaId = NuevaCandidatura();
        var (primera, _) = (await _cola.EncolarConEntradaAsync(TareaAgente.MejorarPerfil, candidaturaId, null, "Primera",
            TestContext.Current.CancellationToken))!.Value;

        var (otra, nueva) = (await _cola.EncolarConEntradaAsync(TareaAgente.MejorarPerfil, candidaturaId, null, "Segunda",
            TestContext.Current.CancellationToken))!.Value;

        Assert.Equal((primera.Id, false), (otra.Id, nueva));
        Assert.Equal("Primera", _cola.TomarEntrada(primera.Id));
        Assert.Equal(1, await ContarAsync());
    }

    [Fact]
    public async Task SinCandidatura_ConUnaEnMarcha_DevuelveEsa_SinCambiarSuEntrada()
    {
        var (primera, _) = (await _cola.EncolarConEntradaAsync(TareaAgente.MejorarPerfil, null, null, "Primera",
            TestContext.Current.CancellationToken))!.Value;

        var (otra, nueva) = (await _cola.EncolarConEntradaAsync(TareaAgente.MejorarPerfil, null, null, "Segunda",
            TestContext.Current.CancellationToken))!.Value;

        Assert.Equal((primera.Id, false), (otra.Id, nueva));
        Assert.Equal("Primera", _cola.TomarEntrada(primera.Id));
        Assert.Equal(1, await ContarAsync());
    }

    [Fact]
    public async Task SueltaOAlReintentar_LaColaPideRepetirlaDesdeSuPantalla()
    {
        var suelta = await Assert.ThrowsAsync<ReglaNegocioException>(() => _cola.EncolarAsync(TareaAgente.MejorarPerfil, null,
            TestContext.Current.CancellationToken));
        var (encolada, _) = (await _cola.EncolarConEntradaAsync(TareaAgente.MejorarPerfil, null, null, "Algo",
            TestContext.Current.CancellationToken))!.Value;
        await _cola.CancelarAsync(encolada.Id, TestContext.Current.CancellationToken);

        var reintento = await Assert.ThrowsAsync<ReglaNegocioException>(() => _cola.ReintentarAsync(encolada.Id,
            TestContext.Current.CancellationToken));

        Assert.Equal((ColaEjecuciones.MensajePideloDesdeSuPantalla, ColaEjecuciones.MensajePideloDesdeSuPantalla),
            (suelta.Message, reintento.Message));
        Assert.Equal(1, await ContarAsync());
    }

    [Fact]
    public async Task SiLaEntradaSePierde_ComoTrasUnReinicio_FallaSinClaudeYPideRepetirla()
    {
        var (encolada, _) = (await _cola.EncolarConEntradaAsync(TareaAgente.MejorarPerfil, null, null, "Algo",
            TestContext.Current.CancellationToken))!.Value;
        _cola.TomarEntrada(encolada.Id);

        Assert.True(await _procesador.ProcesarSiguienteAsync(CancellationToken.None));

        var ejecucion = await LeerAsync(encolada.Id);
        Assert.Equal((EstadoEjecucion.Error, MensajeSinEntrada, 0m), (ejecucion.Estado, ejecucion.Error, ejecucion.CosteUsd));
        Assert.Empty(_claude.Peticiones);
    }

    [Fact]
    public async Task AlCancelarla_LaEntradaNoSeQuedaEnMemoria()
    {
        var (encolada, _) = (await _cola.EncolarConEntradaAsync(TareaAgente.MejorarPerfil, null, null, "Algo",
            TestContext.Current.CancellationToken))!.Value;

        await _cola.CancelarAsync(encolada.Id, TestContext.Current.CancellationToken);

        Assert.Null(_cola.TomarEntrada(encolada.Id));
    }

    [Fact]
    public async Task SiElManejadorNoLaAdmite_NoSeEncolaNada()
    {
        Assert.Null(await _cola.EncolarConEntradaAsync(TareaAgente.MejorarPerfil, CandidaturaQueNoExiste, null, "Algo",
            TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ValidacionException>(() => _cola.EncolarConEntradaAsync(TareaAgente.MejorarPerfil, null, null, " ",
            TestContext.Current.CancellationToken));

        Assert.Equal(0, await ContarAsync());
    }

    [Fact]
    public async Task UnaTareaSinEntrada_ODeEnvioSinElEnvio_ODeEnvioQueNoExiste_NoSeEncola()
    {
        var sinEntrada = await Assert.ThrowsAsync<ReglaNegocioException>(() => _cola.EncolarConEntradaAsync(TareaAgente.ExtraerRegistro,
            null, null, "Algo", TestContext.Current.CancellationToken));
        var deEnvio = await Assert.ThrowsAsync<ReglaNegocioException>(() => _cola.EncolarConEntradaAsync(TareaAgente.ResponderFormulario,
            null, null, "Algo", TestContext.Current.CancellationToken));
        var conEnvio = await Assert.ThrowsAsync<ReglaNegocioException>(() => _cola.EncolarConEntradaAsync(TareaAgente.MejorarPerfil,
            null, 1, "Algo", TestContext.Current.CancellationToken));

        Assert.All([sinEntrada, deEnvio, conEnvio], e => Assert.Equal(MensajesEjecucion.SinManejador, e.Message));
        Assert.Null(await _cola.EncolarDeEnvioAsync(TareaAgente.ResponderFormulario, 999, "Algo", TestContext.Current.CancellationToken));
        Assert.Equal(0, await ContarAsync());
    }
}
