using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Services.Agentes;

/// <summary>Lo que cuenta para el tope en este momento.</summary>
/// <param name="EnCola">El presupuesto de lo que está en cola (todavía sin <see cref="EjecucionAgente.Inicio"/>).</param>
public sealed record GastoActual(GastoDelDia Dia, decimal EnCola)
{
    /// <summary>Lo comprometido además de lo gastado: lo que está en curso y lo que está en cola.</summary>
    public decimal Reservado => Dia.Reservado + EnCola;
}

/// <summary>
/// La cola de ejecuciones (singleton). La fuente de verdad es la BD: el <see cref="Channel{T}"/> solo despierta al
/// <see cref="ProcesadorEjecuciones"/>. Todos los cambios de estado que vienen de fuera (encolar, cancelar) y los del
/// procesador pasan por <see cref="Cerrojo"/>, en contextos cortos, para que no se pisen.
/// </summary>
public sealed class ColaEjecuciones
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly IClock _reloj;
    private readonly RutasCurriculum _rutas;
    private readonly OpcionesEjecutor _opciones;
    private readonly IServiceScopeFactory _ambitos;
    private readonly GuardiaCola _guardia;
    private readonly Channel<int> _senal = Channel.CreateUnbounded<int>(new UnboundedChannelOptions { SingleReader = true });
    private readonly ConcurrentDictionary<int, CancellationTokenSource> _activas = new();
    // La entrada de cada ejecución encolada con EncolarConEntradaAsync, solo en memoria: un reinicio deja Cancelado lo que
    // estaba en cola, así que nunca hace falta después.
    private readonly ConcurrentDictionary<int, string> _entradas = new();

    public ColaEjecuciones(IDbContextFactory<AppDbContext> factory, IClock reloj, RutasCurriculum rutas, OpcionesEjecutor opciones,
        IServiceScopeFactory ambitos, GuardiaCola guardia)
    {
        _guardia = guardia;
        _factory = factory;
        _reloj = reloj;
        _rutas = rutas;
        _opciones = opciones;
        _ambitos = ambitos;
    }

    /// <summary>Reintentar una que salió bien no tiene sentido: se lanza de nuevo desde su pantalla.</summary>
    public const string MensajeYaTerminoBien = "Ya terminó bien: si quieres repetirla, lánzala otra vez desde su pantalla.";

    /// <summary>De uno en uno: encolar, cancelar y los cambios de estado del procesador.</summary>
    internal SemaphoreSlim Cerrojo { get; } = new(1, 1);

    /// <summary>
    /// Encola una tarea. Devuelve null si lo que se pide no existe (404). Si ya hay una en cola o en curso de la misma
    /// tarea (y candidatura), la devuelve con <c>Nueva = false</c> en vez de crear otra (doble clic).
    /// </summary>
    /// <exception cref="ReglaNegocioException">Esta API no lleva la cola (no se procesaría ni debe reservar presupuesto), tarea
    /// sin manejador, sin carpeta Curriculum, sin sitio en el tope de hoy, o es un paso de una preparación (Redactar,
    /// Revisar), que solo se encola con su preparación (<see cref="EncolarAsync(int, int, CancellationToken)"/>), o es una
    /// tarea con entrada (<see cref="IManejadorTareaConEntrada"/>): suelta o al reintentar ya no la tendría
    /// (<see cref="MensajePideloDesdeSuPantalla"/>; las de un envío lo dicen en su propio <see cref="IManejadorTarea.ValidarAsync"/>).</exception>
    public async Task<(EjecucionAgente Ejecucion, bool Nueva)?> EncolarAsync(TareaAgente tarea, int? candidaturaId = null,
        CancellationToken cancelacion = default)
    {
        ValidacionException.ExigirDefinido(tarea, "tarea");
        if (tarea is TareaAgente.Redactar or TareaAgente.Revisar) throw new ReglaNegocioException(MensajeSoloConPreparacion);
        if (!_guardia.LlevaLaCola) throw new ReglaNegocioException(_guardia.Motivo ?? MensajesEjecucion.ColaSinArrancar);
        using var ambito = _ambitos.CreateScope();
        var manejador = Manejador(ambito.ServiceProvider, tarea) ?? throw new ReglaNegocioException(MensajesEjecucion.SinManejador);
        // Las de un envío (ResponderFormulario) siguen dando el mensaje de su manejador, como antes.
        if (manejador is IManejadorTareaConEntrada and not IManejadorTareaDeEnvio)
            throw new ReglaNegocioException(MensajePideloDesdeSuPantalla);
        if (!await manejador.ValidarAsync(candidaturaId, cancelacion)) return null;
        if (!_rutas.HayCarpeta) throw new ReglaNegocioException(RutasCurriculum.MensajeSinCarpeta);

        return await CrearAsync(manejador.Definicion, Parametros(candidaturaId, null), candidaturaId, null, null, cancelacion);
    }

    /// <summary>
    /// Encola una tarea de un envío (<see cref="IManejadorTareaDeEnvio"/>) con su <paramref name="entrada"/>, por
    /// <see cref="EncolarConEntradaAsync"/>. Devuelve null si el envío no existe. Si ya hay una en cola o en curso para ese
    /// envío, la devuelve con <c>Nueva = false</c> sin cambiar su entrada.
    /// </summary>
    /// <exception cref="ReglaNegocioException">Esta API no lleva la cola, la tarea no es de un envío o no tiene manejador, sin
    /// carpeta Curriculum, el envío no la admite o no cabe en el tope de hoy.</exception>
    public Task<(EjecucionAgente Ejecucion, bool Nueva)?> EncolarDeEnvioAsync(TareaAgente tarea, int envioId, string entrada,
        CancellationToken cancelacion = default) =>
        EncolarConEntradaAsync(tarea, null, envioId, entrada, cancelacion);

    /// <summary>
    /// Encola una tarea con entrada (<see cref="IManejadorTareaConEntrada"/>) con su <paramref name="entrada"/>, que solo se
    /// guarda en memoria hasta que el manejador la toma (<see cref="TomarEntrada"/>): un reinicio la pierde. Con
    /// <paramref name="envioId"/>, la tarea tiene que ser de un envío (<see cref="IManejadorTareaDeEnvio"/>) y la candidatura
    /// sale del envío. Devuelve null si lo que se pide no existe (404). Si ya hay una en cola o en curso de la misma tarea,
    /// candidatura y envío, la devuelve con <c>Nueva = false</c> sin cambiar su entrada (doble clic).
    /// </summary>
    /// <exception cref="ArgumentException">Con envío, <paramref name="candidaturaId"/> no es null ni la del envío.</exception>
    /// <exception cref="ReglaNegocioException">Esta API no lleva la cola, la tarea no admite entrada (o no es de un envío, o
    /// lo es y no se da el envío) o no tiene manejador, sin carpeta Curriculum, el manejador no la admite o no cabe en el
    /// tope de hoy.</exception>
    public async Task<(EjecucionAgente Ejecucion, bool Nueva)?> EncolarConEntradaAsync(TareaAgente tarea, int? candidaturaId, int? envioId,
        string entrada, CancellationToken cancelacion = default)
    {
        if (!_guardia.LlevaLaCola) throw new ReglaNegocioException(_guardia.Motivo ?? MensajesEjecucion.ColaSinArrancar);
        using var ambito = _ambitos.CreateScope();
        var manejador = Manejador(ambito.ServiceProvider, tarea);
        if (envioId is { } envio)
        {
            if (manejador is not IManejadorTareaDeEnvio deEnvio) throw new ReglaNegocioException(MensajesEjecucion.SinManejador);
            if (await deEnvio.ValidarEnvioAsync(envio, cancelacion) is not { } delEnvio) return null;
            if (candidaturaId is not null && candidaturaId != delEnvio)
                throw new ArgumentException("La candidatura no es la del envío.", nameof(candidaturaId));
            candidaturaId = delEnvio;
        }
        else if (manejador is not IManejadorTareaConEntrada || manejador is IManejadorTareaDeEnvio)
            throw new ReglaNegocioException(MensajesEjecucion.SinManejador);
        var conEntrada = (IManejadorTareaConEntrada)manejador;
        if (!await conEntrada.ValidarEntradaAsync(candidaturaId, entrada, cancelacion)) return null;
        if (!_rutas.HayCarpeta) throw new ReglaNegocioException(RutasCurriculum.MensajeSinCarpeta);
        return await CrearAsync(conEntrada.Definicion, Parametros(candidaturaId, envioId), candidaturaId, envioId, entrada, cancelacion);
    }

    /// <summary>Los <see cref="EjecucionAgente.ParametrosJson"/> de una tarea suelta: su candidatura y su envío, si los tiene.</summary>
    private static string Parametros(int? candidaturaId, int? envioId) => (candidaturaId, envioId) switch
    {
        ({ } c, { } e) => JsonSerializer.Serialize(new { candidaturaId = c, envioId = e }),
        ({ } c, null) => JsonSerializer.Serialize(new { candidaturaId = c }),
        (null, { } e) => JsonSerializer.Serialize(new { envioId = e }),
        _ => "{}"
    };

    /// <summary>La entrada de <see cref="EncolarConEntradaAsync"/>, que deja de estar en memoria; null si no la hay (o ya se tomó).</summary>
    internal string? TomarEntrada(int ejecucionId) => _entradas.TryRemove(ejecucionId, out var entrada) ? entrada : null;

    /// <summary>
    /// Crea la ejecución en cola dentro del <see cref="Cerrojo"/>, o devuelve la que ya está en cola o en curso de la misma
    /// tarea, candidatura y envío (doble clic), si cabe en el tope de hoy.
    /// </summary>
    private async Task<(EjecucionAgente Ejecucion, bool Nueva)> CrearAsync(DefinicionTarea definicion, string parametros,
        int? candidaturaId, int? envioId, string? entrada, CancellationToken cancelacion)
    {
        var tarea = definicion.Tarea;
        await Cerrojo.WaitAsync(cancelacion);
        try
        {
            await using var db = await _factory.CreateDbContextAsync(cancelacion);
            var activa = await db.EjecucionesAgente
                .Where(e => e.Tarea == tarea && e.CandidaturaId == candidaturaId && e.EnvioId == envioId
                    && (e.Estado == EstadoEjecucion.EnCola || e.Estado == EstadoEjecucion.EnCurso))
                .OrderBy(e => e.Id)
                .FirstOrDefaultAsync(cancelacion);
            if (activa is not null) return (activa, false);

            var ahora = _reloj.AhoraUtc;
            var gasto = await LeerGastoAsync(db, ahora, cancelacion);
            if (!ReglasGasto.CabeEnElTope(gasto.Dia.Gastado, gasto.Reservado, definicion.PresupuestoUsd, _opciones.TopeGastoDiarioUsd))
                throw new ReglaNegocioException(MensajesEjecucion.TopeDiario);

            var ejecucion = EjecucionAgente.Nueva(tarea, parametros, definicion.PresupuestoUsd,
                (int)definicion.TiempoMaximo.TotalSeconds, definicion.Modelo, ahora, candidaturaId);
            ejecucion.EnvioId = envioId;
            // Solo espera su turno si hay otra delante; con la cola vacía empieza enseguida (sin motivo de espera).
            if (await db.EjecucionesAgente.AnyAsync(e => e.Estado == EstadoEjecucion.EnCola || e.Estado == EstadoEjecucion.EnCurso, cancelacion))
                ejecucion.Esperar(MotivoEspera.Turno, null);
            db.EjecucionesAgente.Add(ejecucion);
            await db.SaveChangesAsync(cancelacion);
            // Antes de avisar al procesador, que es quien la toma.
            if (entrada is not null) _entradas[ejecucion.Id] = entrada;
            Avisar(ejecucion.Id);
            return (ejecucion, true);
        }
        finally
        {
            Cerrojo.Release();
        }
    }

    /// <summary>
    /// Encola el paso <paramref name="paso"/> de una preparación: la ejecución que tiene pendiente
    /// (<see cref="Preparacion.EjecucionPendiente"/>), con su tarea, su paso y la candidatura. Devuelve null si la
    /// preparación no existe. Si ya tiene una en cola o en curso, la devuelve con <c>Nueva = false</c> (doble clic).
    /// </summary>
    /// <exception cref="ReglaNegocioException">Esta API no lleva la cola, no hay carpeta Curriculum, la preparación ya ha
    /// terminado o va por otro paso, la tarea no tiene manejador o no cabe en el tope de hoy o en el de la preparación.</exception>
    public Task<(EjecucionAgente Ejecucion, bool Nueva)?> EncolarAsync(int preparacionId, int paso, CancellationToken cancelacion = default) =>
        EncolarPreparacionAsync(preparacionId, p =>
        {
            if (p.EjecucionPendiente is not { } pendiente) throw new ReglaNegocioException(MensajePreparacionTerminada, CodigosPreparacion.NoActiva);
            if (pendiente.Paso != paso) throw new ReglaNegocioException(MensajeOtroPaso, CodigosPreparacion.Cambiada);
        }, cancelacion);

    /// <summary>Una tarea con entrada pedida suelta o al reintentar: su entrada solo vive en memoria y ya no está.</summary>
    public const string MensajePideloDesdeSuPantalla = "Vuelve a pedirlo desde su pantalla.";

    /// <summary>Redactar o Revisar pedidas sueltas, sin preparación.</summary>
    public const string MensajeSoloConPreparacion = "Esta tarea solo se lanza al preparar el CV y la carta de una candidatura.";

    /// <summary>La preparación está en reposo: no tiene ningún paso que lanzar.</summary>
    public const string MensajePreparacionTerminada = Preparacion.MensajeTerminada;

    /// <summary>Se pide lanzar un paso que no es el que tiene pendiente la preparación.</summary>
    public const string MensajeOtroPaso = "Esta preparación ya va por otro paso.";

    /// <summary>
    /// Aplica <paramref name="cambio"/> a la preparación (comprobar el paso, <see cref="Preparacion.Reintentar"/>…) y encola
    /// la ejecución que le queda pendiente, todo en un solo guardado: si no se puede encolar, la preparación no cambia.
    /// Lo que no se puede lanza <see cref="ReglaNegocioException"/> con su <see cref="CodigosPreparacion"/>.
    /// </summary>
    internal async Task<(EjecucionAgente Ejecucion, bool Nueva)?> EncolarPreparacionAsync(int preparacionId, Action<Preparacion> cambio,
        CancellationToken cancelacion)
    {
        if (!_guardia.LlevaLaCola)
            throw new ReglaNegocioException(_guardia.Motivo ?? MensajesEjecucion.ColaSinArrancar, CodigosPreparacion.AgentesNoDisponibles);
        if (!_rutas.HayCarpeta) throw new ReglaNegocioException(RutasCurriculum.MensajeSinCarpeta, CodigosPreparacion.SinCarpetaCurriculum);
        await Cerrojo.WaitAsync(cancelacion);
        try
        {
            await using var db = await _factory.CreateDbContextAsync(cancelacion);
            var preparacion = await db.Preparaciones.FirstOrDefaultAsync(p => p.Id == preparacionId, cancelacion);
            if (preparacion is null) return null;
            cambio(preparacion);
            var viva = await db.EjecucionesAgente
                .Where(e => e.PreparacionId == preparacionId && (e.Estado == EstadoEjecucion.EnCola || e.Estado == EstadoEjecucion.EnCurso))
                .OrderBy(e => e.Id)
                .FirstOrDefaultAsync(cancelacion);
            if (viva is not null) return (viva, false);

            var ejecucion = await NuevaDePreparacionAsync(db, preparacion, _reloj.AhoraUtc, comprobarTopeDiario: true, null, cancelacion);
            await db.SaveChangesAsync(cancelacion);
            Avisar(ejecucion.Id);
            return (ejecucion, true);
        }
        finally
        {
            Cerrojo.Release();
        }
    }

    /// <summary>
    /// Añade al contexto, sin guardar, la ejecución que tiene pendiente <paramref name="preparacion"/>, si cabe en el tope de
    /// la preparación (lo comprometido por todas sus ejecuciones, con lo que ya haya cambiado en este contexto, más el
    /// presupuesto de la nueva) y, con <paramref name="comprobarTopeDiario"/>, en el de hoy. Al encadenar no se mira el de
    /// hoy: lo mira el procesador al empezarla, y si no cabe falla la ejecución y con ella la preparación. Dentro del
    /// <see cref="Cerrojo"/>.
    /// </summary>
    /// <param name="cerrando">La ejecución que se está cerrando en este mismo guardado (en la BD sigue en curso): no cuenta
    /// como otra delante en la cola.</param>
    /// <exception cref="ReglaNegocioException">La preparación está en reposo, su tarea no tiene manejador o no cabe en un tope.</exception>
    internal async Task<EjecucionAgente> NuevaDePreparacionAsync(AppDbContext db, Preparacion preparacion, DateTime ahoraUtc,
        bool comprobarTopeDiario, int? cerrando, CancellationToken cancelacion)
    {
        var (tarea, paso) = preparacion.EjecucionPendiente
            ?? throw new ReglaNegocioException(MensajePreparacionTerminada, CodigosPreparacion.NoActiva);
        DefinicionTarea definicion;
        using (var ambito = _ambitos.CreateScope())
            definicion = (Manejador(ambito.ServiceProvider, tarea)
                ?? throw new ReglaNegocioException(MensajesEjecucion.SinManejador, CodigosPreparacion.AgentesNoDisponibles)).Definicion;

        if (comprobarTopeDiario)
        {
            var gasto = await LeerGastoAsync(db, ahoraUtc, cancelacion);
            if (!ReglasGasto.CabeEnElTope(gasto.Dia.Gastado, gasto.Reservado, definicion.PresupuestoUsd, _opciones.TopeGastoDiarioUsd))
                throw new ReglaNegocioException(MensajesEjecucion.TopeDiario, CodigosPreparacion.TopeDiario);
        }
        // Con seguimiento: la que se está cerrando en este contexto cuenta con su coste, no con lo que dice aún la BD.
        var suyas = await db.EjecucionesAgente.Where(e => e.PreparacionId == preparacion.Id).ToListAsync(cancelacion);
        if (!ReglasGasto.CabeEnElTope(ReglasGasto.Comprometido(suyas), 0m, definicion.PresupuestoUsd, _opciones.TopePreparacionUsd))
            throw new ReglaNegocioException(MensajesEjecucion.TopePreparacion, CodigosPreparacion.TopePreparacion);

        var parametros = JsonSerializer.Serialize(new { candidaturaId = preparacion.CandidaturaId, preparacionId = preparacion.Id, paso });
        var ejecucion = EjecucionAgente.Nueva(tarea, parametros, definicion.PresupuestoUsd, (int)definicion.TiempoMaximo.TotalSeconds,
            definicion.Modelo, ahoraUtc, preparacion.CandidaturaId);
        ejecucion.PreparacionId = preparacion.Id;
        ejecucion.Paso = paso;
        if (await db.EjecucionesAgente.AnyAsync(e => e.Id != cerrando
                && (e.Estado == EstadoEjecucion.EnCola || e.Estado == EstadoEjecucion.EnCurso), cancelacion))
            ejecucion.Esperar(MotivoEspera.Turno, null);
        db.EjecucionesAgente.Add(ejecucion);
        return ejecucion;
    }

    /// <summary>
    /// Cancela: en cola, al momento; en curso, la marca y corta el proceso (el procesador la deja Cancelada en cuanto
    /// muere). Si la lleva otra copia de la API, solo se marca y esa la corta al verlo (la vigila mientras corre). Si esta
    /// API lleva la cola y no la está procesando (no tiene su corte), nadie la va a terminar: queda Cancelada al momento,
    /// para que no se quede colgada con el presupuesto reservado. Si es un paso de una preparación, la preparación queda
    /// Cancelada cuando lo hace la ejecución (<see cref="OrquestadorPreparacion"/>). Devuelve null si no existe.
    /// </summary>
    /// <exception cref="ReglaNegocioException">Ya ha terminado.</exception>
    public async Task<EjecucionAgente?> CancelarAsync(int id, CancellationToken cancelacion = default)
    {
        await Cerrojo.WaitAsync(cancelacion);
        try
        {
            await using var db = await _factory.CreateDbContextAsync(cancelacion);
            var ejecucion = await db.EjecucionesAgente.FirstOrDefaultAsync(e => e.Id == id, cancelacion);
            if (ejecucion is null) return null;

            await PedirCancelacionAsync(db, ejecucion, cancelacion);
            await db.SaveChangesAsync(cancelacion);
            if (ejecucion.EsTerminal) _entradas.TryRemove(id, out _);
            await CortarAsync(ejecucion);
            return ejecucion;
        }
        finally
        {
            Cerrojo.Release();
        }
    }

    /// <summary>
    /// La parte de <see cref="CancelarAsync"/> que cambia la BD, sin guardar: dentro del <see cref="Cerrojo"/>. Si la
    /// ejecución termina aquí, lo apunta en su preparación. Después de guardar hay que llamar a <see cref="CortarAsync"/>.
    /// </summary>
    internal async Task PedirCancelacionAsync(AppDbContext db, EjecucionAgente ejecucion, CancellationToken cancelacion)
    {
        var ahora = _reloj.AhoraUtc;
        ejecucion.PedirCancelacion(ahora);
        if (ejecucion.Estado == EstadoEjecucion.EnCurso && _guardia.LlevaLaCola && !_activas.ContainsKey(ejecucion.Id))
            ejecucion.ConfirmarCancelacion(ahora, null, null, null);
        if (ejecucion.EsTerminal) await OrquestadorPreparacion.AlCerrarAsync(db, ejecucion, null, this, NullLogger.Instance, ahora, cancelacion);
    }

    /// <summary>Corta el proceso de una ejecución en curso que lleva esta API (ya marcada y guardada).</summary>
    internal async Task CortarAsync(EjecucionAgente ejecucion)
    {
        if (ejecucion.Estado != EstadoEjecucion.EnCurso || !_activas.TryGetValue(ejecucion.Id, out var corte)) return;
        try
        {
            await corte.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            // El procesador acaba de terminarla: su estado final ya no depende de este corte.
        }
    }

    /// <summary>Vuelve a encolar la misma tarea con los mismos parámetros, revalidados. Null si no existe la ejecución o lo que pedía.</summary>
    /// <exception cref="ReglaNegocioException">Todavía no ha terminado, no se puede encolar o es un paso de una preparación
    /// (lo repite la preparación, con su paso: <see cref="OrquestadorPreparacion.ReintentarAsync"/>).</exception>
    public async Task<(EjecucionAgente Ejecucion, bool Nueva)?> ReintentarAsync(int id, CancellationToken cancelacion = default)
    {
        EjecucionAgente? anterior;
        await using (var db = await _factory.CreateDbContextAsync(cancelacion))
            anterior = await db.EjecucionesAgente.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, cancelacion);
        if (anterior is null) return null;
        if (anterior.PreparacionId is not null) throw new ReglaNegocioException(MensajesEjecucion.PasoDePreparacion);
        if (!anterior.EsTerminal) throw new ReglaNegocioException("Todavía no ha terminado.");
        if (anterior.Estado == EstadoEjecucion.Ok) throw new ReglaNegocioException(MensajeYaTerminoBien);
        return await EncolarAsync(anterior.Tarea, anterior.CandidaturaId, cancelacion);
    }

    /// <summary>¿Hay un manejador registrado para esa tarea?</summary>
    public bool TieneManejador(TareaAgente tarea)
    {
        using var ambito = _ambitos.CreateScope();
        return Manejador(ambito.ServiceProvider, tarea) is not null;
    }

    /// <summary>Gasto de hoy y presupuesto comprometido, leídos de la BD (la suma es en memoria: SQLite no suma decimal).</summary>
    public static async Task<GastoActual> LeerGastoAsync(AppDbContext db, DateTime ahoraUtc, CancellationToken cancelacion = default)
    {
        // Un margen de un día por delante y por detrás cubre cualquier desfase de Madrid; GastadoHoy filtra el día exacto.
        var desde = ahoraUtc.AddDays(-1);
        var candidatas = await db.EjecucionesAgente.AsNoTracking()
            .Where(e => (e.Inicio != null && e.Inicio >= desde) || e.Estado == EstadoEjecucion.EnCola || e.Estado == EstadoEjecucion.EnCurso)
            .ToListAsync(cancelacion);
        var dia = ReglasGasto.GastadoHoy(candidatas, ahoraUtc);
        var enCola = candidatas.Where(e => e.Estado == EstadoEjecucion.EnCola).Sum(e => e.PresupuestoUsd);
        return new GastoActual(dia, enCola);
    }

    internal static IManejadorTarea? Manejador(IServiceProvider servicios, TareaAgente tarea) =>
        servicios.GetServices<IManejadorTarea>().FirstOrDefault(m => m.Definicion.Tarea == tarea);

    /// <summary>Despierta al procesador.</summary>
    internal void Avisar(int id) => _senal.Writer.TryWrite(id);

    /// <summary>Espera un aviso o a que pase el intervalo de sondeo.</summary>
    internal async Task EsperarAvisoAsync(CancellationToken cancelacion)
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancelacion);
        limite.CancelAfter(_opciones.IntervaloSondeo);
        try
        {
            await _senal.Reader.WaitToReadAsync(limite.Token);
            while (_senal.Reader.TryRead(out _)) { }
        }
        catch (OperationCanceledException) when (!cancelacion.IsCancellationRequested)
        {
            // Ha pasado el intervalo: se vuelve a mirar la BD.
        }
    }

    /// <summary>Apunta el corte de una ejecución que empieza (dentro del <see cref="Cerrojo"/>).</summary>
    internal void Registrar(int id, CancellationTokenSource corte) => _activas[id] = corte;

    internal void Quitar(int id) => _activas.TryRemove(id, out _);
}
