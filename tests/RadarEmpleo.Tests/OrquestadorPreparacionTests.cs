using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Tests.Api;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="OrquestadorPreparacion"/> sobre la cola y el procesador de verdad, con el ejecutor falso, un reloj fijo, una
/// BD SQLite temporal y una carpeta Curriculum temporal. Los manejadores de Redactar y Revisar son de prueba: hacen con la
/// preparación lo que harán los de D2 y D3 (cambiarla en su propio contexto y devolver el paso siguiente). Nunca se lanza
/// Claude. El procesador se mueve a mano (<see cref="ProcesarTodoAsync"/>) salvo en los tests de cancelar en curso.
/// </summary>
public sealed class OrquestadorPreparacionTests : IAsyncLifetime
{
    /// <summary>02/12/2026 a las 11:00 de Madrid: lejos de medianoche y de los cambios de hora.</summary>
    private static readonly DateTime Ahora = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);

    private const decimal PresupuestoRedactar = 1.00m, PresupuestoRevisar = 0.50m;

    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"radar-orquestador-{Guid.NewGuid():N}");
    private readonly RelojFijo _reloj = new(Ahora);
    private readonly TestDbContextFactory _factory;
    private readonly RutasCurriculum _rutas;
    private readonly EjecutorClaudeFalso _falso;
    private readonly ServiceProvider _servicios;
    private readonly GuardiaCola _guardia;
    private readonly int _candidatura;
    private OpcionesEjecutor _opciones;
    private ColaEjecuciones _cola;
    private ProcesadorEjecuciones _procesador;
    private OrquestadorPreparacion _orquestador;

    private readonly LogDePrueba _log = new();
    private readonly ChoquesDePrueba _choques = new();

    /// <summary>
    /// Hace fallar con <see cref="DbUpdateConcurrencyException"/> los próximos <see cref="Pendientes"/> guardados que cambian
    /// a la vez una preparación y una ejecución (cerrar un paso, cancelar), como si otra petición hubiera guardado la
    /// preparación entre medias. Los guardados del manejador (solo la preparación) no los toca.
    /// </summary>
    private sealed class ChoquesDePrueba : SaveChangesInterceptor
    {
        public int Pendientes { get; set; }
        public int Provocados { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var cambios = eventData.Context!.ChangeTracker;
            if (Pendientes > 0 && cambios.Entries<Preparacion>().Any(e => e.State == EntityState.Modified)
                && cambios.Entries<EjecucionAgente>().Any(e => e.State is EntityState.Modified or EntityState.Added))
            {
                Pendientes--;
                Provocados++;
                throw new DbUpdateConcurrencyException("Choque de prueba.");
            }
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    /// <summary>Guarda los errores que escribe el procesador, ya formateados.</summary>
    private sealed class LogDePrueba : ILogger<ProcesadorEjecuciones>
    {
        public List<string> Errores { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error) lock (Errores) Errores.Add(formatter(state, exception));
        }
    }

    /// <summary>Lo que devuelve cada revisión, en orden: true aprueba; false anota fallos. Sin nada más, aprueba.</summary>
    private readonly Queue<bool> _revisiones = new();

    /// <summary>Si no es null, lo que hace el manejador al aplicar en vez de lo normal (D2/D3 simulados).</summary>
    private Func<EjecucionAgente, Task<ResultadoTarea>>? _alAplicar;

    public OrquestadorPreparacionTests()
    {
        var carpeta = Path.Combine(_raiz, "Curriculum");
        FabricaApi.CopiarDatosEjemplo(carpeta);
        _rutas = new RutasCurriculum(carpeta);

        var opcionesBd = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder { DataSource = Path.Combine(_raiz, "radar.db") }.ToString())
            .AddInterceptors(_choques).Options;
        using (var db = new AppDbContext(opcionesBd))
        {
            db.Database.EnsureCreated();
            var empresa = new Empresa { Nombre = "Acme", NombreNormalizado = "acme" };
            var candidatura = Candidatura.Nueva(empresa, "Desarrollador .NET", _reloj.AhoraUtc, Origen.Manual);
            db.Candidaturas.Add(candidatura);
            db.SaveChanges();
            _candidatura = candidatura.Id;
        }
        _factory = new TestDbContextFactory(opcionesBd);

        _opciones = new OpcionesEjecutor("claude.exe", [], Path.Combine(_raiz, "datos"), 15m, "2.1.185")
        {
            IntervaloSondeo = TimeSpan.FromMilliseconds(20)
        };
        _falso = new EjecutorClaudeFalso(_reloj);
        _servicios = new ServiceCollection()
            .AddScoped<IManejadorTarea>(_ => new ManejadorPaso(TareaAgente.Redactar, PresupuestoRedactar, this))
            .AddScoped<IManejadorTarea>(_ => new ManejadorPaso(TareaAgente.Revisar, PresupuestoRevisar, this))
            .BuildServiceProvider();
        _guardia = new GuardiaCola(_opciones);
        (_cola, _procesador, _orquestador) = Montar(_opciones);
    }

    /// <summary>Cola, procesador y orquestador con estas opciones (para cambiar los topes).</summary>
    private (ColaEjecuciones, ProcesadorEjecuciones, OrquestadorPreparacion) Montar(OpcionesEjecutor opciones)
    {
        _opciones = opciones;
        var ambitos = _servicios.GetRequiredService<IServiceScopeFactory>();
        var cola = new ColaEjecuciones(_factory, _reloj, _rutas, opciones, ambitos, _guardia);
        var bloqueo = new BloqueoCompartido(_rutas, NullLogger<BloqueoCompartido>.Instance,
            pid => pid == Environment.ProcessId ? Ahora.AddDays(-1) : null);
        var procesador = new ProcesadorEjecuciones(_factory, _reloj, _rutas, opciones, cola, bloqueo, _falso, new LectorCurriculum(_rutas),
            ambitos, _guardia, _log);
        return (cola, procesador, new OrquestadorPreparacion(_factory, _reloj, cola));
    }

    private void CambiarTopes(decimal? diario = null, decimal? preparacion = null)
    {
        var opciones = _opciones with { TopeGastoDiarioUsd = diario ?? _opciones.TopeGastoDiarioUsd };
        opciones = opciones with { TopePreparacionUsd = preparacion ?? _opciones.TopePreparacionUsd };
        _procesador.Dispose();
        (_cola, _procesador, _orquestador) = Montar(opciones);
    }

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        await _procesador.StopAsync(CancellationToken.None);
        _procesador.Dispose();
        await _servicios.DisposeAsync();
        _guardia.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_raiz, recursive: true); } catch (IOException) { /* temporal */ }
    }

    /// <summary>
    /// Manejador de prueba de Redactar o Revisar. Al aplicar hace lo que harán los de verdad: Redactar pasa la preparación a
    /// Revisando; Revisar la aprueba o anota fallos (según <see cref="_revisiones"/>). Devuelve el paso siguiente si queda activa.
    /// </summary>
    private sealed class ManejadorPaso(TareaAgente tarea, decimal presupuesto, OrquestadorPreparacionTests test) : IManejadorTarea
    {
        public DefinicionTarea Definicion { get; } =
            new(tarea, presupuesto, TimeSpan.FromMinutes(5), CarpetaTrabajo.Ejecucion, "", null, null, null, "prueba");

        public Task<bool> ValidarAsync(int? candidaturaId, CancellationToken cancelacion) => Task.FromResult(true);

        public Task<PreparacionTarea> ConstruirAsync(EjecucionAgente ejecucion, ContextoTarea contexto, CancellationToken cancelacion) =>
            Task.FromResult(PreparacionTarea.ConClaude(contexto.Peticion(Definicion,
                ConstructorArgumentos.Construir(Definicion, """{"type":"object"}""", new ValoresArgumentos(contexto.CarpetaDatos)), "Prompt")));

        public Task<ResultadoTarea> AplicarAsync(EjecucionAgente ejecucion, RespuestaClaude respuesta, CancellationToken cancelacion) =>
            test._alAplicar is { } alAplicar ? alAplicar(ejecucion) : test.AplicarComoD2Async(ejecucion);
    }

    /// <summary>Lo que hace el manejador de prueba por defecto, en su propio contexto (como D2 y D3).</summary>
    private async Task<ResultadoTarea> AplicarComoD2Async(EjecucionAgente ejecucion)
    {
        await using var db = _factory.CreateDbContext();
        var p = await db.Preparaciones.SingleAsync(x => x.Id == ejecucion.PreparacionId);
        if (ejecucion.Tarea == TareaAgente.Redactar) p.PasarARevision(_reloj.AhoraUtc, "[]", "[]", "[]");
        else if (_revisiones.Count == 0 || _revisiones.Dequeue()) p.Aprobar(_reloj.AhoraUtc, "{}");
        else p.AnotarFallos(_reloj.AhoraUtc, """{"fallos":[]}""");
        await db.SaveChangesAsync();
        return new ResultadoTarea($"Hecho {ejecucion.Tarea}.", null, p.EsActiva ? new PasoPreparacion(p.Id, p.Paso) : null);
    }

    /// <summary>Una preparación de la candidatura (o de otra), llevada a su estado con <paramref name="llevar"/>.</summary>
    private async Task<int> NuevaAsync(Action<Preparacion>? llevar = null, int? candidaturaId = null)
    {
        await using var db = _factory.CreateDbContext();
        var p = Preparacion.Nueva(candidaturaId ?? _candidatura, "CVs/CV_Ejemplo_Persona_NET.docx", "NET", true, "Semana 2026-11-30", _reloj.AhoraUtc);
        llevar?.Invoke(p);
        db.Preparaciones.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>Otra candidatura: solo puede haber una preparación activa por candidatura.</summary>
    private async Task<int> OtraCandidaturaAsync()
    {
        await using var db = _factory.CreateDbContext();
        var empresa = await db.Empresas.FirstAsync();
        var otra = Candidatura.Nueva(empresa, "Programador Angular", _reloj.AhoraUtc, Origen.Manual);
        db.Candidaturas.Add(otra);
        await db.SaveChangesAsync();
        return otra.Id;
    }

    private async Task<Preparacion> LeerAsync(int id)
    {
        await using var db = _factory.CreateDbContext();
        return await db.Preparaciones.AsNoTracking().SingleAsync(p => p.Id == id);
    }

    private async Task<List<EjecucionAgente>> EjecucionesAsync(int preparacionId)
    {
        await using var db = _factory.CreateDbContext();
        return await db.EjecucionesAgente.AsNoTracking().Where(e => e.PreparacionId == preparacionId).OrderBy(e => e.Id).ToListAsync();
    }

    private async Task<EjecucionAgente> EjecucionAsync(int id)
    {
        await using var db = _factory.CreateDbContext();
        return await db.EjecucionesAgente.AsNoTracking().SingleAsync(e => e.Id == id);
    }

    /// <summary>Procesa la cola hasta vaciarla (los pasos encadenados también). Devuelve cuántas ha procesado.</summary>
    private async Task<int> ProcesarTodoAsync()
    {
        var procesadas = 0;
        while (await _procesador.ProcesarSiguienteAsync(CancellationToken.None)) procesadas++;
        return procesadas;
    }

    // --- Empezar ---

    [Fact]
    public async Task Empezar_EncolaRedactarPaso1_YLaPreparacionSigueEnColaHastaQueEmpieza()
    {
        var id = await NuevaAsync();

        var empezada = await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.NotNull(empezada);
        var (preparacion, nueva) = empezada.Value;
        Assert.True(nueva);
        Assert.Equal((EstadoPreparacion.EnCola, 0), (preparacion.Estado, preparacion.Paso));
        var ejecucion = Assert.Single(await EjecucionesAsync(id));
        Assert.Equal((TareaAgente.Redactar, EstadoEjecucion.EnCola, 1, _candidatura), (ejecucion.Tarea, ejecucion.Estado, ejecucion.Paso, ejecucion.CandidaturaId));
        Assert.Equal($$"""{"candidaturaId":{{_candidatura}},"preparacionId":{{id}},"paso":1}""", ejecucion.ParametrosJson);
        Assert.Equal(PresupuestoRedactar, ejecucion.PresupuestoUsd);
        Assert.Equal(300, ejecucion.TiempoMaximoSegundos);
        Assert.Null(ejecucion.Espera);
    }

    [Fact]
    public async Task Empezar_DosVeces_NoEncolaOtra()
    {
        var id = await NuevaAsync();
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        var otra = await _cola.EncolarAsync(id, 1, TestContext.Current.CancellationToken);
        var otraVez = await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.NotNull(otra);
        Assert.False(otra.Value.Nueva);
        Assert.Equal((await EjecucionesAsync(id)).Single().Id, otra.Value.Ejecucion.Id);
        Assert.NotNull(otraVez);
        Assert.False(otraVez.Value.Nueva);
        Assert.Equal((EstadoPreparacion.EnCola, 0), (otraVez.Value.Preparacion.Estado, otraVez.Value.Preparacion.Paso));
        Assert.Single(await EjecucionesAsync(id));
    }

    [Fact]
    public async Task Empezar_UnaQueNoExiste_EsNull_YNoCreaNada()
    {
        Assert.Null(await _orquestador.EmpezarAsync(999, TestContext.Current.CancellationToken));
        await using var db = _factory.CreateDbContext();
        Assert.Equal(0, await db.EjecucionesAgente.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task EncolarUnPasoQueNoEsElPendiente_O_UnaTerminada_Lanza409_YNoCreaNada()
    {
        var enCola = await NuevaAsync();
        var lista = await NuevaAsync(p =>
        {
            p.EmpezarRedaccion(Ahora);
            p.PasarARevision(Ahora, null, null, null);
            p.Aprobar(Ahora, null);
        });

        var otroPaso = await Assert.ThrowsAsync<ReglaNegocioException>(() => _cola.EncolarAsync(enCola, 2, TestContext.Current.CancellationToken));
        var terminada = await Assert.ThrowsAsync<ReglaNegocioException>(() => _orquestador.EmpezarAsync(lista, TestContext.Current.CancellationToken));

        Assert.Equal(("Esta preparación ya va por otro paso.", CodigosPreparacion.Cambiada), (otroPaso.Message, otroPaso.Codigo));
        Assert.Equal(CodigosPreparacion.NoActiva, terminada.Codigo);
        Assert.Equal("Esta preparación ya ha terminado.", terminada.Message);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(0, await db.EjecucionesAgente.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(TareaAgente.Redactar)]
    [InlineData(TareaAgente.Revisar)]
    public async Task RedactarORevisarSueltas_SinPreparacion_Lanzan409_YNoCreanNada(TareaAgente tarea)
    {
        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => _cola.EncolarAsync(tarea, _candidatura, TestContext.Current.CancellationToken));

        Assert.Equal("Esta tarea solo se lanza al preparar el CV y la carta de una candidatura.", error.Message);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(0, await db.EjecucionesAgente.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    // --- Encadenado ---

    [Fact]
    public async Task CaminoFeliz_RedactaRevisaYQuedaLista_ConElCosteSumado()
    {
        var id = await NuevaAsync();
        Preparacion? mientrasRedacta = null;
        _falso.AntesDeResponder = async (peticion, _) =>
        {
            if (peticion.Tarea == TareaAgente.Redactar) mientrasRedacta = await LeerAsync(id);
        };
        _falso.Programar(TareaAgente.Redactar, new RespuestaFalsa(CosteUsd: 0.30m));
        _falso.Programar(TareaAgente.Revisar, new RespuestaFalsa(CosteUsd: 0.12m));
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(2, await ProcesarTodoAsync());

        Assert.NotNull(mientrasRedacta);
        Assert.Equal((EstadoPreparacion.Redactando, 1, Ahora), (mientrasRedacta.Estado, mientrasRedacta.Paso, mientrasRedacta.Inicio));
        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Lista, 2, 0.42m), (p.Estado, p.Paso, p.CosteUsd));
        var ejecuciones = await EjecucionesAsync(id);
        Assert.Equal([(TareaAgente.Redactar, 1, EstadoEjecucion.Ok), (TareaAgente.Revisar, 2, EstadoEjecucion.Ok)],
            ejecuciones.Select(e => (e.Tarea, e.Paso ?? 0, e.Estado)));
        Assert.Equal($$"""{"candidaturaId":{{_candidatura}},"preparacionId":{{id}},"paso":2}""", ejecuciones[1].ParametrosJson);
    }

    [Fact]
    public async Task ElPasoEncadenado_SeEncolaAlCerrarElAnterior_SinEsperarTurnoPorEl()
    {
        var id = await NuevaAsync();
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.True(await _procesador.ProcesarSiguienteAsync(CancellationToken.None));

        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Revisando, 2), (p.Estado, p.Paso));
        var ejecuciones = await EjecucionesAsync(id);
        Assert.Equal(2, ejecuciones.Count);
        Assert.Equal(EstadoEjecucion.Ok, ejecuciones[0].Estado);
        Assert.Equal((TareaAgente.Revisar, EstadoEjecucion.EnCola, 2, PresupuestoRevisar),
            (ejecuciones[1].Tarea, ejecuciones[1].Estado, ejecuciones[1].Paso, ejecuciones[1].PresupuestoUsd));
        // La anterior ya está cerrada en el mismo guardado: no cuenta como otra delante.
        Assert.Null(ejecuciones[1].Espera);
    }

    [Fact]
    public async Task ConFallosEnCadaRevision_CorrigeDosVecesYQuedaConFallos()
    {
        var id = await NuevaAsync();
        foreach (var _ in Enumerable.Range(0, 3)) _revisiones.Enqueue(false);
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(6, await ProcesarTodoAsync());

        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.ConFallos, 6, 2), (p.Estado, p.Paso, p.Vuelta));
        Assert.Equal(0.06m, p.CosteUsd); // 6 pasos de 0,01 (lo que cuesta cada respuesta del falso)
        Assert.Equal(
            [(TareaAgente.Redactar, 1), (TareaAgente.Revisar, 2), (TareaAgente.Redactar, 3), (TareaAgente.Revisar, 4),
             (TareaAgente.Redactar, 5), (TareaAgente.Revisar, 6)],
            (await EjecucionesAsync(id)).Select(e => (e.Tarea, e.Paso ?? 0)));
    }

    [Fact]
    public async Task UnaCorreccionYLuegoAprobada_QuedaLista()
    {
        var id = await NuevaAsync();
        _revisiones.Enqueue(false);
        _revisiones.Enqueue(true);
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(4, await ProcesarTodoAsync());

        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Lista, 4, 1), (p.Estado, p.Paso, p.Vuelta));
    }

    [Fact]
    public async Task SiFallaClaude_LaPreparacionQuedaEnErrorConSuMensaje_YRecuerdaElPaso()
    {
        var id = await NuevaAsync();
        _falso.Programar(TareaAgente.Redactar, new RespuestaFalsa(ModoFalso.Error, CosteUsd: 0.05m));
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(1, await ProcesarTodoAsync());

        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Error, EstadoPreparacion.Redactando), (p.Estado, p.EstadoAlFallar));
        Assert.Equal(MensajesEjecucion.ErrorDeClaude, p.Error);
        Assert.Equal(0.05m, p.CosteUsd);
        Assert.Equal(Ahora, p.Fin);
        Assert.Equal(EstadoEjecucion.Error, Assert.Single(await EjecucionesAsync(id)).Estado);
    }

    [Fact]
    public async Task SiClaudeLlegaAlLimiteDeUso_LaPreparacionLoDice()
    {
        var id = await NuevaAsync();
        _falso.Programar(TareaAgente.Redactar, new RespuestaFalsa(ModoFalso.LimiteDeUso));
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(1, await ProcesarTodoAsync());

        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Error, EstadoPreparacion.Redactando), (p.Estado, p.EstadoAlFallar));
        Assert.Equal("Se ha llegado al límite de uso de Claude. Reintenta cuando se restablezca.", p.Error);
        var ejecucion = Assert.Single(await EjecucionesAsync(id));
        Assert.Equal((EstadoEjecucion.Error, MensajesEjecucion.LimiteDeUso), (ejecucion.Estado, ejecucion.Error));
    }

    [Fact]
    public async Task SiElManejadorNoPuedeAplicar_LaPreparacionQuedaEnErrorConSuMensaje()
    {
        var id = await NuevaAsync();
        _alAplicar = _ => throw new ReglaNegocioException("El CV de partida ya no está en la carpeta.");
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        await ProcesarTodoAsync();

        var p = await LeerAsync(id);
        Assert.Equal(EstadoPreparacion.Error, p.Estado);
        Assert.Equal("El CV de partida ya no está en la carpeta.", p.Error);
    }

    [Fact]
    public async Task SiElSiguientePasoEsViejo_NoSeEncola_YLaPreparacionQuedaEnError()
    {
        var id = await NuevaAsync();
        _alAplicar = async e =>
        {
            var resultado = await AplicarComoD2Async(e);
            return resultado with { Siguiente = resultado.Siguiente! with { Paso = 7 } };
        };
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(1, await ProcesarTodoAsync());

        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Error, EstadoPreparacion.Revisando), (p.Estado, p.EstadoAlFallar));
        Assert.Equal(MensajesEjecucion.Inesperado, p.Error);
        var ejecucion = Assert.Single(await EjecucionesAsync(id));
        Assert.Equal($"La ejecución {ejecucion.Id} (paso 1) de la preparación {id} terminó bien con un siguiente paso que no es el " +
            $"pendiente ({id}, 7), con la preparación en Revisando (paso 2): queda en Error.", Assert.Single(_log.Errores));
    }

    [Fact]
    public async Task SiElManejadorTerminaSinSiguienteConLaPreparacionActiva_QuedaEnError()
    {
        var id = await NuevaAsync();
        _alAplicar = async e => (await AplicarComoD2Async(e)) with { Siguiente = null };
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(1, await ProcesarTodoAsync());

        var p = await LeerAsync(id);
        Assert.Equal(EstadoPreparacion.Error, p.Estado);
        Assert.Equal(MensajesEjecucion.Inesperado, p.Error);
        var ejecucion = Assert.Single(await EjecucionesAsync(id));
        Assert.Equal($"La ejecución {ejecucion.Id} (paso 1) de la preparación {id} terminó bien sin siguiente paso, con la " +
            "preparación en Revisando (paso 2): queda en Error.", Assert.Single(_log.Errores));
    }

    // --- Choques al guardar la preparación (tokens de concurrencia) ---

    /// <summary>Provoca <paramref name="choques"/> choques al cerrar la primera ejecución de Redactar (ya empezada).</summary>
    private void ChocarAlCerrarRedactar(int choques) =>
        _falso.AntesDeResponder = (peticion, _) =>
        {
            if (peticion.Tarea == TareaAgente.Redactar && _choques.Provocados == 0) _choques.Pendientes = choques;
            return Task.CompletedTask;
        };

    [Fact]
    public async Task AlCerrarUnPaso_SiChocaDosVeces_LoRepiteYEncadenaIgual()
    {
        var id = await NuevaAsync();
        ChocarAlCerrarRedactar(2);
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(2, await ProcesarTodoAsync());

        Assert.Equal(2, _choques.Provocados);
        Assert.Equal((EstadoPreparacion.Lista, 0.02m), ((await LeerAsync(id)).Estado, (await LeerAsync(id)).CosteUsd));
        Assert.Equal([EstadoEjecucion.Ok, EstadoEjecucion.Ok], (await EjecucionesAsync(id)).Select(e => e.Estado));
        Assert.Empty(_log.Errores);
    }

    [Fact]
    public async Task AlCerrarUnPaso_SiChocaSiempre_LaEjecucionTerminaComoTerminoYLaPreparacionQuedaEnErrorConSuCoste()
    {
        var id = await NuevaAsync();
        ChocarAlCerrarRedactar(int.MaxValue);
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(1, await ProcesarTodoAsync());

        // Los 3 intentos; el cierre de emergencia va con UPDATE directos, que no pasan por los tokens.
        Assert.Equal(3, _choques.Provocados);
        var ejecucion = Assert.Single(await EjecucionesAsync(id));
        Assert.Equal((EstadoEjecucion.Ok, "Hecho Redactar.", null, 0.01m),
            (ejecucion.Estado, ejecucion.Resumen, ejecucion.Error, ejecucion.CosteUsd));
        // No se encadena Revisar: la preparación queda en Error y «Reintentar» lo repite.
        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Error, EstadoPreparacion.Revisando, MensajesEjecucion.Inesperado, 0.01m, Ahora, Ahora),
            (p.Estado, p.EstadoAlFallar, p.Error, p.CosteUsd, p.FechaEstado, p.Fin));
        Assert.Equal([$"La preparación de la ejecución {ejecucion.Id} ha cambiado entre medias 3 veces al cerrarla."], _log.Errores);
    }

    [Fact]
    public async Task AlCerrarUnPaso_SiChocaSiempre_SumaElCosteALoQueYaLlevaba()
    {
        // De un paso anterior (como tras un «Reintentar»): 0,25 que no se pueden perder.
        var id = await NuevaAsync(p => p.SumarCoste(0.25m));
        ChocarAlCerrarRedactar(int.MaxValue);
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        await ProcesarTodoAsync();

        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Error, 0.26m), (p.Estado, p.CosteUsd));
    }

    [Fact]
    public async Task AlCerrarUnPaso_SiChocaSiempreConLaPreparacionYaCancelada_SoloLeSumaElCoste()
    {
        var id = await NuevaAsync();
        ChocarAlCerrarRedactar(int.MaxValue);
        // Eduardo la cancela en el hueco entre el guardado del manejador y el cierre de la ejecución.
        _alAplicar = async _ =>
        {
            await using var db = _factory.CreateDbContext();
            (await db.Preparaciones.SingleAsync(x => x.Id == id)).Cancelar(_reloj.AhoraUtc);
            await db.SaveChangesAsync();
            return new ResultadoTarea("Hecho Redactar.", null);
        };
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(1, await ProcesarTodoAsync());

        Assert.Equal(3, _choques.Provocados);
        Assert.Equal(EstadoEjecucion.Ok, Assert.Single(await EjecucionesAsync(id)).Estado);
        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Cancelada, null, null, 0.01m), (p.Estado, p.EstadoAlFallar, p.Error, p.CosteUsd));
    }

    [Fact]
    public async Task Cancelar_SiChocaDosVeces_LoRepiteYQuedaCancelada()
    {
        var id = await NuevaAsync();
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);
        _choques.Pendientes = 2;

        var preparacion = await _orquestador.CancelarAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(2, _choques.Provocados);
        Assert.NotNull(preparacion);
        Assert.Equal(EstadoPreparacion.Cancelada, (await LeerAsync(id)).Estado);
        Assert.Equal(EstadoEjecucion.Cancelada, Assert.Single(await EjecucionesAsync(id)).Estado);
    }

    [Fact]
    public async Task Cancelar_SiChocaSiempre_Lanza409EnEspanol_YNoCambiaNada()
    {
        var id = await NuevaAsync();
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);
        _choques.Pendientes = int.MaxValue;

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => _orquestador.CancelarAsync(id, TestContext.Current.CancellationToken));

        Assert.Equal(("La preparación acaba de cambiar; vuelve a intentarlo.", CodigosPreparacion.Cambiada), (error.Message, error.Codigo));
        Assert.Equal(3, _choques.Provocados);
        Assert.Equal(EstadoPreparacion.EnCola, (await LeerAsync(id)).Estado);
        Assert.Equal(EstadoEjecucion.EnCola, Assert.Single(await EjecucionesAsync(id)).Estado);
    }

    // --- Topes ---

    [Theory]
    [InlineData("1.30", EstadoPreparacion.Lista)] // 0,80 de Redactar + 0,50 de presupuesto de Revisar: justo cabe
    [InlineData("1.29", EstadoPreparacion.Error)]
    public async Task TopeDeLaPreparacion_SiElSiguientePasoNoCabe_QuedaEnErrorSinEncolarlo(string tope, EstadoPreparacion final)
    {
        CambiarTopes(preparacion: decimal.Parse(tope, System.Globalization.CultureInfo.InvariantCulture));
        var id = await NuevaAsync();
        _falso.Programar(TareaAgente.Redactar, new RespuestaFalsa(CosteUsd: 0.80m));
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        await ProcesarTodoAsync();

        var p = await LeerAsync(id);
        Assert.Equal(final, p.Estado);
        var ejecuciones = await EjecucionesAsync(id);
        Assert.Equal(EstadoEjecucion.Ok, ejecuciones[0].Estado);
        if (final == EstadoPreparacion.Lista) return;
        Assert.Single(ejecuciones);
        Assert.Equal(MensajesEjecucion.TopePreparacion, p.Error);
        Assert.Equal(EstadoPreparacion.Revisando, p.EstadoAlFallar);
        Assert.Equal(0.80m, p.CosteUsd);
    }

    [Fact]
    public async Task TopeDeLaPreparacion_CuentaElPresupuestoEnteroDeUnPasoSinCosteConocido()
    {
        // Redactar se corta por tiempo sin coste: cuenta su presupuesto (1,00); con 1,40 de tope, Reintentar no cabe (1,00 + 1,00).
        CambiarTopes(preparacion: 1.40m);
        var id = await NuevaAsync();
        _falso.Programar(TareaAgente.Redactar, new RespuestaFalsa(ModoFalso.Error, CosteUsd: null));
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);
        await ProcesarTodoAsync();
        Assert.Equal(1.00m, (await LeerAsync(id)).CosteUsd);

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => _orquestador.ReintentarAsync(id, TestContext.Current.CancellationToken));

        Assert.Equal((MensajesEjecucion.TopePreparacion, CodigosPreparacion.TopePreparacion), (error.Message, error.Codigo));
        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Error, 1), (p.Estado, p.Paso)); // no ha cambiado
        Assert.Single(await EjecucionesAsync(id));
    }

    [Fact]
    public async Task TopeDiario_SiElPasoEncadenadoNoCabeHoy_FallaAlEmpezarYLaPreparacionQuedaEnError()
    {
        CambiarTopes(diario: 1.20m);
        var id = await NuevaAsync();
        _falso.Programar(TareaAgente.Redactar, new RespuestaFalsa(CosteUsd: 0.80m));
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.Equal(2, await ProcesarTodoAsync());

        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Error, EstadoPreparacion.Revisando), (p.Estado, p.EstadoAlFallar));
        Assert.Equal(MensajesEjecucion.TopeDiario, p.Error);
        var ejecuciones = await EjecucionesAsync(id);
        Assert.Equal((EstadoEjecucion.Error, MensajesEjecucion.TopeDiario), (ejecuciones[1].Estado, ejecuciones[1].Error));
    }

    [Fact]
    public async Task Empezar_SinSitioEnElTopeDeHoy_Lanza409_YNoCreaNada()
    {
        CambiarTopes(diario: 0.90m);
        var id = await NuevaAsync();

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken));

        Assert.Equal((MensajesEjecucion.TopeDiario, CodigosPreparacion.TopeDiario), (error.Message, error.Codigo));
        Assert.Empty(await EjecucionesAsync(id));
    }

    // --- Reintentar ---

    [Fact]
    public async Task Reintentar_DesdeError_RepiteElPasoEnElQueFallo()
    {
        var id = await NuevaAsync();
        _falso.ProgramarSecuencia(TareaAgente.Revisar, new RespuestaFalsa(ModoFalso.Error));
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);
        await ProcesarTodoAsync();
        Assert.Equal((EstadoPreparacion.Error, EstadoPreparacion.Revisando), ((await LeerAsync(id)).Estado, (await LeerAsync(id)).EstadoAlFallar));

        var preparacion = await _orquestador.ReintentarAsync(id, TestContext.Current.CancellationToken);

        Assert.NotNull(preparacion);
        Assert.Equal((EstadoPreparacion.Revisando, 3), (preparacion.Estado, preparacion.Paso));
        var nueva = (await EjecucionesAsync(id))[^1];
        Assert.Equal((TareaAgente.Revisar, EstadoEjecucion.EnCola, 3), (nueva.Tarea, nueva.Estado, nueva.Paso));

        await ProcesarTodoAsync();
        Assert.Equal(EstadoPreparacion.Lista, (await LeerAsync(id)).Estado);
    }

    [Fact]
    public async Task Reintentar_DesdeErrorEnCola_VuelveAEmpezarPorElPaso1()
    {
        var id = await NuevaAsync(p => p.Fallar(Ahora, "Mal"));

        var preparacion = await _orquestador.ReintentarAsync(id, TestContext.Current.CancellationToken);

        Assert.NotNull(preparacion);
        Assert.Equal((EstadoPreparacion.EnCola, 0), (preparacion.Estado, preparacion.Paso));
        var ejecucion = Assert.Single(await EjecucionesAsync(id));
        Assert.Equal((TareaAgente.Redactar, 1), (ejecucion.Tarea, ejecucion.Paso));
    }

    [Fact]
    public async Task Reintentar_DesdeConFallos_PideUnaCorreccionMas()
    {
        var id = await NuevaAsync();
        foreach (var _ in Enumerable.Range(0, 3)) _revisiones.Enqueue(false);
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);
        await ProcesarTodoAsync();

        var preparacion = await _orquestador.ReintentarAsync(id, TestContext.Current.CancellationToken);

        Assert.NotNull(preparacion);
        Assert.Equal((EstadoPreparacion.Corrigiendo, 7, 3, 3), (preparacion.Estado, preparacion.Paso, preparacion.Vuelta, preparacion.VueltasMaximas));
        Assert.Equal((TareaAgente.Redactar, 7), ((await EjecucionesAsync(id))[^1].Tarea, (await EjecucionesAsync(id))[^1].Paso));
    }

    [Fact]
    public async Task Reintentar_UnaActivaOLista_Lanza409_YUnaQueNoExisteEsNull()
    {
        var id = await NuevaAsync();
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => _orquestador.ReintentarAsync(id, TestContext.Current.CancellationToken));

        Assert.Equal(("Solo se puede reintentar una preparación que ha fallado o ha quedado con fallos.", CodigosPreparacion.NoReintentable),
            (error.Message, error.Codigo));
        Assert.Single(await EjecucionesAsync(id));
        Assert.Null(await _orquestador.ReintentarAsync(999, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Reintentar_ConUnPasoVivo_Lanza409_YNoCambiaNada()
    {
        // No debería pasar (en reposo no tiene ninguno), pero si pasa no se reintenta en silencio.
        var id = await NuevaAsync(p =>
        {
            p.EmpezarRedaccion(Ahora);
            p.Fallar(Ahora, "Mal");
        });
        await using (var db = _factory.CreateDbContext())
        {
            var viva = EjecucionAgente.Nueva(TareaAgente.Redactar, "{}", PresupuestoRedactar, 300, null, Ahora, _candidatura);
            viva.PreparacionId = id;
            viva.Paso = 1;
            db.EjecucionesAgente.Add(viva);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => _orquestador.ReintentarAsync(id, TestContext.Current.CancellationToken));

        Assert.Equal(("Esta preparación ya tiene un paso en marcha: espera a que termine.", CodigosPreparacion.Cambiada), (error.Message, error.Codigo));
        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Error, 1), (p.Estado, p.Paso));
        Assert.Single(await EjecucionesAsync(id));
    }

    [Fact]
    public async Task ReintentarSueltaLaEjecucionDeUnPaso_Lanza409_YNoEncolaNada()
    {
        var id = await NuevaAsync();
        _falso.Programar(TareaAgente.Redactar, new RespuestaFalsa(ModoFalso.Error));
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);
        await ProcesarTodoAsync();
        var fallida = Assert.Single(await EjecucionesAsync(id));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => _cola.ReintentarAsync(fallida.Id, TestContext.Current.CancellationToken));

        Assert.Equal(MensajesEjecucion.PasoDePreparacion, error.Message);
        Assert.Single(await EjecucionesAsync(id));
    }

    // --- Cancelar ---

    [Fact]
    public async Task Cancelar_EnCola_CancelaLaPreparacionYSuEjecucionAlMomento()
    {
        var id = await NuevaAsync();
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);
        _reloj.Avanzar(TimeSpan.FromMinutes(1));

        var preparacion = await _orquestador.CancelarAsync(id, TestContext.Current.CancellationToken);

        Assert.NotNull(preparacion);
        Assert.Equal((EstadoPreparacion.Cancelada, Ahora.AddMinutes(1), 0m), (preparacion.Estado, preparacion.Fin, preparacion.CosteUsd));
        Assert.Equal(EstadoEjecucion.Cancelada, Assert.Single(await EjecucionesAsync(id)).Estado);
        Assert.Equal(0, await ProcesarTodoAsync());
    }

    [Fact]
    public async Task Cancelar_EnCurso_LaDejaCanceladaYCortaLaEjecucion_SinEncolarElSiguiente()
    {
        var id = await NuevaAsync();
        _falso.Programar(TareaAgente.Redactar, new RespuestaFalsa(ModoFalso.NoResponde));
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);
        var ejecucionId = (await EjecucionesAsync(id)).Single().Id;
        var procesando = _procesador.ProcesarSiguienteAsync(CancellationToken.None);
        await Esperar.HastaAsync(() => EjecucionAsync(ejecucionId), e => e.Pid is not null, e => $"La ejecución sigue en {e.Estado}.");

        var preparacion = await _orquestador.CancelarAsync(id, TestContext.Current.CancellationToken);

        Assert.NotNull(preparacion);
        Assert.Equal(EstadoPreparacion.Cancelada, preparacion.Estado);
        Assert.True(await procesando);
        var ejecucion = Assert.Single(await EjecucionesAsync(id));
        Assert.Equal(EstadoEjecucion.Cancelada, ejecucion.Estado);
        Assert.Equal(1, _falso.Canceladas);
        var p = await LeerAsync(id);
        Assert.Equal(EstadoPreparacion.Cancelada, p.Estado);
        // Cortada sin coste conocido: cuenta su presupuesto entero.
        Assert.Equal(PresupuestoRedactar, p.CosteUsd);
    }

    [Fact]
    public async Task CancelarLaEjecucionCuandoClaudeYaHaRespondido_NoEncadenaElSiguiente_YLaPreparacionQuedaCancelada()
    {
        var id = await NuevaAsync();
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);
        var ejecucionId = (await EjecucionesAsync(id)).Single().Id;
        // Ya ha respondido (no mira el corte): la cancelación solo deja la marca y la respuesta llega como buena.
        _falso.AntesDeResponder = async (_, _) => await _cola.CancelarAsync(ejecucionId);

        Assert.Equal(1, await ProcesarTodoAsync());

        var p = await LeerAsync(id);
        Assert.Equal(EstadoPreparacion.Cancelada, p.Estado);
        Assert.Equal(0.01m, p.CosteUsd);
        var ejecucion = Assert.Single(await EjecucionesAsync(id));
        Assert.Equal((EstadoEjecucion.Ok, true), (ejecucion.Estado, ejecucion.CancelacionPedida));
    }

    [Fact]
    public async Task Cancelar_UnaTerminada_Lanza409_YUnaQueNoExisteEsNull()
    {
        var id = await NuevaAsync(p => p.Cancelar(Ahora));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => _orquestador.CancelarAsync(id, TestContext.Current.CancellationToken));

        Assert.Equal(("Esta preparación ya ha terminado.", CodigosPreparacion.NoActiva), (error.Message, error.Codigo));
        Assert.Null(await _orquestador.CancelarAsync(999, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CancelarSueltaLaEjecucionDeUnPaso_CancelaTambienLaPreparacion()
    {
        var id = await NuevaAsync();
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);
        var ejecucion = (await EjecucionesAsync(id)).Single();

        await _cola.CancelarAsync(ejecucion.Id, TestContext.Current.CancellationToken);

        var p = await LeerAsync(id);
        Assert.Equal(EstadoPreparacion.Cancelada, p.Estado);
        Assert.Equal(EstadoEjecucion.Cancelada, (await EjecucionAsync(ejecucion.Id)).Estado);
    }

    // --- Recuperación al arrancar ---

    [Fact]
    public async Task AlArrancar_LasActivasQuedanEnErrorConSuPaso_YLasDeReposoNoCambian()
    {
        // Se cayó justo después de que el manejador guardara Revisando y antes de cerrar la ejecución de Redactar.
        var cortada = await NuevaAsync(p =>
        {
            p.EmpezarRedaccion(Ahora);
            p.PasarARevision(Ahora, null, null, null);
        });
        var enCola = await NuevaAsync(candidaturaId: await OtraCandidaturaAsync());
        var lista = await NuevaAsync(p =>
        {
            p.EmpezarRedaccion(Ahora);
            p.PasarARevision(Ahora, null, null, null);
            p.Aprobar(Ahora, null);
        });
        await using (var db = _factory.CreateDbContext())
        {
            var enCurso = EjecucionAgente.Nueva(TareaAgente.Redactar, "{}", PresupuestoRedactar, 300, null, Ahora, _candidatura);
            enCurso.PreparacionId = cortada;
            enCurso.Paso = 1;
            enCurso.Empezar(Ahora, null, null);
            db.EjecucionesAgente.Add(enCurso);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        _reloj.Avanzar(TimeSpan.FromMinutes(10));

        Assert.True(await _procesador.RecuperarAsync(TestContext.Current.CancellationToken));

        var p = await LeerAsync(cortada);
        Assert.Equal((EstadoPreparacion.Error, EstadoPreparacion.Revisando), (p.Estado, p.EstadoAlFallar));
        Assert.Equal("Se cortó porque la app se cerró mientras trabajaba.", p.Error);
        Assert.Equal(Ahora.AddMinutes(10), p.Fin);
        Assert.Equal(PresupuestoRedactar, p.CosteUsd); // en curso sin coste conocido: su presupuesto
        var q = await LeerAsync(enCola);
        Assert.Equal((EstadoPreparacion.Error, EstadoPreparacion.EnCola), (q.Estado, q.EstadoAlFallar));
        Assert.Equal(Preparacion.MensajeInterrumpida, q.Error);
        var r = await LeerAsync(lista);
        Assert.Equal((EstadoPreparacion.Lista, Ahora), (r.Estado, r.Fin));

        // «Reintentar» repite el paso que tocaba.
        var reintentada = await _orquestador.ReintentarAsync(cortada, TestContext.Current.CancellationToken);
        Assert.NotNull(reintentada);
        Assert.Equal((EstadoPreparacion.Revisando, 3), (reintentada.Estado, reintentada.Paso));
        Assert.Equal((TareaAgente.Revisar, EstadoEjecucion.EnCola, 3),
            ((await EjecucionesAsync(cortada))[^1].Tarea, (await EjecucionesAsync(cortada))[^1].Estado, (await EjecucionesAsync(cortada))[^1].Paso));
    }

    [Fact]
    public async Task AlArrancar_ElPasoQueEsperabaEnColaSeCancela_YLaPreparacionQuedaEnError()
    {
        var id = await NuevaAsync();
        await _orquestador.EmpezarAsync(id, TestContext.Current.CancellationToken);

        Assert.True(await _procesador.RecuperarAsync(TestContext.Current.CancellationToken));

        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Error, EstadoPreparacion.EnCola, 0m), (p.Estado, p.EstadoAlFallar, p.CosteUsd));
        Assert.Equal(Preparacion.MensajeInterrumpida, p.Error);
        Assert.Equal(EstadoEjecucion.Cancelada, Assert.Single(await EjecucionesAsync(id)).Estado);
        Assert.Equal(0, await ProcesarTodoAsync());
    }

    // --- Volver a revisar ---

    /// <summary>Una preparación que redacta y revisa a la primera (0,01 + 0,01) y queda Lista en el paso 2.</summary>
    private async Task<int> ListaAsync()
    {
        var id = await NuevaAsync();
        await _orquestador.EmpezarAsync(id);
        Assert.Equal(2, await ProcesarTodoAsync());
        Assert.Equal(EstadoPreparacion.Lista, (await LeerAsync(id)).Estado);
        return id;
    }

    [Fact]
    public async Task VolverARevisar_DesdeLista_EncolaSoloRevisarYVuelveALista_ConElCosteSumado()
    {
        var id = await ListaAsync();
        _reloj.Avanzar(TimeSpan.FromMinutes(1));

        var preparacion = await _orquestador.VolverARevisarAsync(id, TestContext.Current.CancellationToken);

        Assert.NotNull(preparacion);
        Assert.Equal((EstadoPreparacion.Revisando, 3, 0, (EstadoPreparacion?)EstadoPreparacion.Lista),
            (preparacion.Estado, preparacion.Paso, preparacion.Vuelta, preparacion.EstadoAntesDeRevisar));
        var nueva = (await EjecucionesAsync(id))[^1];
        Assert.Equal((TareaAgente.Revisar, EstadoEjecucion.EnCola, 3, PresupuestoRevisar), (nueva.Tarea, nueva.Estado, nueva.Paso, nueva.PresupuestoUsd));

        Assert.Equal(1, await ProcesarTodoAsync());

        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Lista, 3, 0, 0.03m, (EstadoPreparacion?)null, (string?)null),
            (p.Estado, p.Paso, p.Vuelta, p.CosteUsd, p.EstadoAntesDeRevisar, p.AvisoRevision));
        Assert.Equal(3, (await EjecucionesAsync(id)).Count);
    }

    [Fact]
    public async Task VolverARevisar_SiEncuentraFallos_QuedaEnConFallosSinCorregirSola()
    {
        var id = await ListaAsync();
        _revisiones.Enqueue(false);

        await _orquestador.VolverARevisarAsync(id, TestContext.Current.CancellationToken);
        Assert.Equal(1, await ProcesarTodoAsync());

        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.ConFallos, 0, VeredictoRevision.Corregir, (EstadoPreparacion?)null),
            (p.Estado, p.Vuelta, p.Veredicto, p.EstadoAntesDeRevisar));
        Assert.Equal(3, (await EjecucionesAsync(id)).Count);
    }

    [Fact]
    public async Task VolverARevisar_SiFallaClaude_VuelveAListaConElAviso_SinPasarPorError()
    {
        var id = await ListaAsync();
        _falso.Programar(TareaAgente.Revisar, new RespuestaFalsa(ModoFalso.Error, CosteUsd: 0.05m));

        await _orquestador.VolverARevisarAsync(id, TestContext.Current.CancellationToken);
        Assert.Equal(1, await ProcesarTodoAsync());

        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Lista, VeredictoRevision.Lista, (string?)null, (EstadoPreparacion?)null, MensajesEjecucion.ErrorDeClaude, 0.07m),
            (p.Estado, p.Veredicto, p.Error, p.EstadoAlFallar, p.AvisoRevision, p.CosteUsd));
        Assert.Equal(EstadoEjecucion.Error, (await EjecucionesAsync(id))[^1].Estado);
    }

    [Fact]
    public async Task VolverARevisar_SiSeCancela_VuelveAListaConElAviso()
    {
        var id = await ListaAsync();
        await _orquestador.VolverARevisarAsync(id, TestContext.Current.CancellationToken);

        var preparacion = await _orquestador.CancelarAsync(id, TestContext.Current.CancellationToken);

        Assert.NotNull(preparacion);
        Assert.Equal((EstadoPreparacion.Lista, Preparacion.MensajeRevisionCancelada, 0.02m),
            (preparacion.Estado, preparacion.AvisoRevision, preparacion.CosteUsd));
        Assert.Equal(EstadoEjecucion.Cancelada, (await EjecucionesAsync(id))[^1].Estado);
        Assert.Equal(0, await ProcesarTodoAsync());
    }

    [Theory]
    [InlineData("0.52", true)] // 0,02 gastado + 0,50 de presupuesto de Revisar: justo cabe
    [InlineData("0.51", false)]
    public async Task VolverARevisar_NoSeSaltaElTopeDeLaPreparacion_YSiNoCabeNoCambiaNada(string tope, bool cabe)
    {
        var id = await ListaAsync();
        CambiarTopes(preparacion: decimal.Parse(tope, System.Globalization.CultureInfo.InvariantCulture));

        if (cabe)
        {
            Assert.Equal(EstadoPreparacion.Revisando, (await _orquestador.VolverARevisarAsync(id, TestContext.Current.CancellationToken))!.Estado);
            return;
        }
        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => _orquestador.VolverARevisarAsync(id, TestContext.Current.CancellationToken));

        Assert.Equal((MensajesEjecucion.TopePreparacion, CodigosPreparacion.TopePreparacion), (error.Message, error.Codigo));
        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Lista, 2, (EstadoPreparacion?)null), (p.Estado, p.Paso, p.EstadoAntesDeRevisar));
        Assert.Equal(2, (await EjecucionesAsync(id)).Count);
    }

    [Fact]
    public async Task VolverARevisar_SinSitioEnElTopeDeHoy_Lanza409_YNoCambiaNada()
    {
        var id = await ListaAsync();
        CambiarTopes(diario: 0.51m);

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => _orquestador.VolverARevisarAsync(id, TestContext.Current.CancellationToken));

        Assert.Equal((MensajesEjecucion.TopeDiario, CodigosPreparacion.TopeDiario), (error.Message, error.Codigo));
        Assert.Equal((EstadoPreparacion.Lista, 2), ((await LeerAsync(id)).Estado, (await LeerAsync(id)).Paso));
        Assert.Equal(2, (await EjecucionesAsync(id)).Count);
    }

    [Fact]
    public async Task VolverARevisar_UnaActivaOConFallosDeReglas_Lanza409_YUnaQueNoExisteEsNull()
    {
        var activa = await NuevaAsync();
        await _orquestador.EmpezarAsync(activa, TestContext.Current.CancellationToken);
        var deReglas = await NuevaAsync(p =>
        {
            p.EmpezarRedaccion(Ahora);
            foreach (var _ in Enumerable.Range(0, 3)) p.AnotarFallos(Ahora, """{"fallos":[]}""");
        }, await OtraCandidaturaAsync());

        foreach (var id in new[] { activa, deReglas })
        {
            var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => _orquestador.VolverARevisarAsync(id, TestContext.Current.CancellationToken));
            Assert.Equal((Preparacion.MensajeNoRevisable, CodigosPreparacion.NoRevisable), (error.Message, error.Codigo));
        }
        Assert.Single(await EjecucionesAsync(activa));
        Assert.Empty(await EjecucionesAsync(deReglas));
        Assert.Null(await _orquestador.VolverARevisarAsync(999, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task VolverARevisar_SiAlCerrarChocaSiempre_ElCierreDeEmergenciaLaDevuelveAListaConElAviso()
    {
        var id = await ListaAsync();
        _falso.Programar(TareaAgente.Revisar, new RespuestaFalsa(ModoFalso.Error, CosteUsd: 0.05m));
        await _orquestador.VolverARevisarAsync(id, TestContext.Current.CancellationToken);
        _choques.Pendientes = int.MaxValue;

        Assert.Equal(1, await ProcesarTodoAsync());

        Assert.Equal(3, _choques.Provocados);
        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Lista, (string?)null, (EstadoPreparacion?)null, (EstadoPreparacion?)null, MensajesEjecucion.ErrorDeClaude, 0.07m),
            (p.Estado, p.Error, p.EstadoAlFallar, p.EstadoAntesDeRevisar, p.AvisoRevision, p.CosteUsd));
    }

    [Fact]
    public async Task VolverARevisar_SiAlCerrarChocaSiempreYSeHabiaCancelado_VuelveAListaConElAvisoDeCancelada()
    {
        var id = await ListaAsync();
        await _orquestador.VolverARevisarAsync(id, TestContext.Current.CancellationToken);
        var ejecucionId = (await EjecucionesAsync(id))[^1].Id;
        _falso.AntesDeResponder = async (_, _) =>
        {
            await _cola.CancelarAsync(ejecucionId);
            _choques.Pendientes = int.MaxValue;
        };
        // Claude ya ha respondido, pero el manejador no llega a guardar la revisión.
        _alAplicar = _ => Task.FromResult(new ResultadoTarea("Hecho Revisar.", null));

        Assert.Equal(1, await ProcesarTodoAsync());

        Assert.Equal(3, _choques.Provocados);
        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Lista, (EstadoPreparacion?)null, Preparacion.MensajeRevisionCancelada),
            (p.Estado, p.EstadoAntesDeRevisar, p.AvisoRevision));
    }

    [Fact]
    public async Task AlArrancar_UnaQueRevisabaOtraVez_VuelveComoEstabaConElAviso()
    {
        var id = await NuevaAsync(p =>
        {
            p.EmpezarRedaccion(Ahora);
            p.PasarARevision(Ahora, null, null, null);
            p.Aprobar(Ahora, null);
            p.VolverARevisar(Ahora);
        });

        Assert.True(await _procesador.RecuperarAsync(TestContext.Current.CancellationToken));

        var p = await LeerAsync(id);
        Assert.Equal((EstadoPreparacion.Lista, (string?)null, (EstadoPreparacion?)null, Preparacion.MensajeInterrumpida),
            (p.Estado, p.Error, p.EstadoAntesDeRevisar, p.AvisoRevision));
    }
}
