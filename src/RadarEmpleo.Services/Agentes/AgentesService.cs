using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Lo que la API necesita de los agentes: encolar, cancelar y reintentar (a través de <see cref="ColaEjecuciones"/>),
/// la lista y el detalle de las ejecuciones, el estado y el gasto de hoy. Los métodos que buscan por id devuelven null
/// si no existe (404).
/// </summary>
public sealed class AgentesService
{
    public const int LimitePorDefecto = 50;
    public const int LimiteMaximo = 200;

    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly IClock _reloj;
    private readonly ColaEjecuciones _cola;
    private readonly IEjecutorClaude _ejecutor;
    private readonly OpcionesEjecutor _opciones;
    private readonly GuardiaCola _guardia;

    public AgentesService(IDbContextFactory<AppDbContext> factory, IClock reloj, ColaEjecuciones cola, IEjecutorClaude ejecutor,
        OpcionesEjecutor opciones, GuardiaCola guardia)
    {
        _guardia = guardia;
        _factory = factory;
        _reloj = reloj;
        _cola = cola;
        _ejecutor = ejecutor;
        _opciones = opciones;
    }

    /// <summary>Encola una tarea (o devuelve la que ya estaba activa, con <c>Nueva = false</c>). Null si lo pedido no existe.</summary>
    public async Task<(EjecucionAgenteDto Ejecucion, bool Nueva)?> EncolarAsync(TareaAgente tarea, int? candidaturaId = null,
        CancellationToken cancelacion = default)
    {
        var encolada = await _cola.EncolarAsync(tarea, candidaturaId, cancelacion);
        return encolada is { } e ? ((await ObtenerAsync(e.Ejecucion.Id, cancelacion))!, e.Nueva) : null;
    }

    /// <summary>El 409 de pedir otra mejora del perfil con una en marcha.</summary>
    public const string MensajeMejoraEnMarcha = "Claude ya está mejorando el perfil: espera a que termine para pedir otra mejora.";

    /// <summary>
    /// Encola una MejorarPerfil. A diferencia de las demás tareas, si ya hay una en cola o en curso no la devuelve: 409 con
    /// <see cref="CodigosPropuestasPerfil.EnMarcha"/> y su <c>ejecucionId</c>, para no pagar dos veces lo mismo.
    /// </summary>
    /// <exception cref="ReglaNegocioException">Ya hay una en marcha, o no se puede encolar (sin carpeta o perfil, el tope…).</exception>
    public async Task<EjecucionAgenteDto> EncolarMejorarPerfilAsync(CancellationToken cancelacion = default)
    {
        // Su ValidarAsync no devuelve false nunca: o lanza o se puede.
        var (ejecucion, nueva) = (await EncolarAsync(TareaAgente.MejorarPerfil, cancelacion: cancelacion))!.Value;
        if (!nueva)
            throw new ReglaNegocioException(MensajeMejoraEnMarcha, CodigosPropuestasPerfil.EnMarcha)
            {
                Extensiones = new Dictionary<string, object?> { ["ejecucionId"] = ejecucion.Id }
            };
        return ejecucion;
    }

    /// <summary>El 409 de pegar otras preguntas con Claude respondiendo las de antes.</summary>
    public const string MensajePreguntasEnMarcha =
        "Claude ya está respondiendo las preguntas de esta solicitud: espera a que termine para pegar otras.";

    /// <summary>
    /// Encola una ResponderFormulario con las preguntas pegadas en la hoja de la solicitud <paramref name="envioId"/>. Null si
    /// el envío no existe. Como MejorarPerfil, con una en marcha para la misma solicitud no la devuelve: 409
    /// <see cref="CodigosEnvio.PreguntasEnMarcha"/> con su <c>ejecucionId</c>.
    /// </summary>
    /// <exception cref="ValidacionException">Las preguntas no valen (<see cref="ReglasFormulario.Partir"/>).</exception>
    /// <exception cref="ReglaNegocioException">Ya hay una en marcha, el envío no la admite o no se puede encolar (el tope…).</exception>
    public async Task<EjecucionAgenteDto?> EncolarResponderFormularioAsync(int envioId, string? preguntas, CancellationToken cancelacion = default)
    {
        var entrada = string.Join('\n', ReglasFormulario.Partir(preguntas));
        if (await _cola.EncolarDeEnvioAsync(TareaAgente.ResponderFormulario, envioId, entrada, cancelacion) is not { } encolar) return null;
        var (encolada, nueva) = encolar;
        if (!nueva)
            throw new ReglaNegocioException(MensajePreguntasEnMarcha, CodigosEnvio.PreguntasEnMarcha)
            {
                Extensiones = new Dictionary<string, object?> { ["ejecucionId"] = encolada.Id }
            };
        return await ObtenerAsync(encolada.Id, cancelacion);
    }

    /// <summary>
    /// Lo que ha dejado una ResponderFormulario de la solicitud <paramref name="envioId"/>: sin respuestas mientras no ha
    /// terminado bien. Null si no existe (o es de otra tarea u otra solicitud).
    /// </summary>
    public async Task<RespuestasFormularioDto?> RespuestasFormularioAsync(int envioId, int ejecucionId, CancellationToken cancelacion = default)
    {
        await using var db = await _factory.CreateDbContextAsync(cancelacion);
        var ejecucion = await db.EjecucionesAgente.AsNoTracking().FirstOrDefaultAsync(
            e => e.Id == ejecucionId && e.EnvioId == envioId && e.Tarea == TareaAgente.ResponderFormulario, cancelacion);
        return ejecucion is null ? null : new RespuestasFormularioDto(ejecucion.Id, envioId, ejecucion.Estado, ejecucion.Error,
            ejecucion.Estado == EstadoEjecucion.Ok ? ManejadorResponderFormulario.LeerGuardado(ejecucion.ResultadoJson) : []);
    }

    /// <summary>
    /// Las respuestas de la última ResponderFormulario de la solicitud <paramref name="envioId"/> que terminó bien, para
    /// verlas y copiarlas desde el móvil sin pasar por las ejecuciones de los agentes. <c>Existe</c> a false si el envío no
    /// existe; <c>Ultimas</c> a null si no hay ninguna con respuestas.
    /// </summary>
    public async Task<(bool Existe, RespuestasFormularioDto? Ultimas)> UltimasRespuestasFormularioAsync(int envioId,
        CancellationToken cancelacion = default)
    {
        await using var db = await _factory.CreateDbContextAsync(cancelacion);
        if (!await db.Envios.AnyAsync(e => e.Id == envioId, cancelacion)) return (false, null);
        var ejecucion = await db.EjecucionesAgente.AsNoTracking()
            .Where(e => e.EnvioId == envioId && e.Tarea == TareaAgente.ResponderFormulario && e.Estado == EstadoEjecucion.Ok)
            .OrderByDescending(e => e.Id).FirstOrDefaultAsync(cancelacion);
        var respuestas = ManejadorResponderFormulario.LeerGuardado(ejecucion?.ResultadoJson);
        return (true, ejecucion is null || respuestas.Count == 0 ? null
            : new RespuestasFormularioDto(ejecucion.Id, envioId, ejecucion.Estado, null, respuestas));
    }

    /// <summary>Cancela una ejecución; null si no existe.</summary>
    /// <exception cref="ReglaNegocioException">Ya ha terminado.</exception>
    public async Task<EjecucionAgenteDto?> CancelarAsync(int id, CancellationToken cancelacion = default) =>
        await _cola.CancelarAsync(id, cancelacion) is null ? null : await ObtenerAsync(id, cancelacion);

    /// <summary>Crea otra ejecución con los mismos parámetros; null si no existe.</summary>
    /// <exception cref="ReglaNegocioException">Todavía no ha terminado, o no se puede encolar.</exception>
    public async Task<(EjecucionAgenteDto Ejecucion, bool Nueva)?> ReintentarAsync(int id, CancellationToken cancelacion = default)
    {
        var encolada = await _cola.ReintentarAsync(id, cancelacion);
        return encolada is { } e ? ((await ObtenerAsync(e.Ejecucion.Id, cancelacion))!, e.Nueva) : null;
    }

    /// <summary>De la más reciente a la más antigua.</summary>
    /// <exception cref="ValidacionException">El límite no está entre 1 y 200, o la tarea no existe.</exception>
    public async Task<List<EjecucionAgenteDto>> ListarAsync(TareaAgente? tarea = null, int? candidaturaId = null, int limite = LimitePorDefecto,
        CancellationToken cancelacion = default)
    {
        if (limite is < 1 or > LimiteMaximo)
            throw new ValidacionException($"El límite tiene que estar entre 1 y {LimiteMaximo}.", "limite");
        if (tarea is { } t) ValidacionException.ExigirDefinido(t, "tarea");

        await using var db = await _factory.CreateDbContextAsync(cancelacion);
        var consulta = Consulta(db);
        if (tarea is { } filtroTarea) consulta = consulta.Where(e => e.Tarea == filtroTarea);
        if (candidaturaId is { } filtroCandidatura) consulta = consulta.Where(e => e.CandidaturaId == filtroCandidatura);
        var ejecuciones = await consulta.OrderByDescending(e => e.Id).Take(limite).ToListAsync(cancelacion);
        return await ADtosAsync(db, ejecuciones, cancelacion);
    }

    public async Task<EjecucionAgenteDto?> ObtenerAsync(int id, CancellationToken cancelacion = default)
    {
        await using var db = await _factory.CreateDbContextAsync(cancelacion);
        var ejecucion = await Consulta(db).FirstOrDefaultAsync(e => e.Id == id, cancelacion);
        return ejecucion is null ? null : (await ADtosAsync(db, [ejecucion], cancelacion))[0];
    }

    /// <summary>Gasto de hoy (día de Madrid) contra el tope.</summary>
    public async Task<GastoHoyDto> GastoHoyAsync(CancellationToken cancelacion = default)
    {
        await using var db = await _factory.CreateDbContextAsync(cancelacion);
        return AGasto(await ColaEjecuciones.LeerGastoAsync(db, _reloj.AhoraUtc, cancelacion));
    }

    /// <summary>Estado para Ajustes y la página Agentes. Lo de la disponibilidad lo decide la API (canal, configuración y modo).</summary>
    public async Task<EstadoAgentesDto> EstadoAsync(bool disponibles, string? motivoNoDisponibles, CancellationToken cancelacion = default)
    {
        var version = await _ejecutor.VersionAsync(cancelacion);
        await using var db = await _factory.CreateDbContextAsync(cancelacion);
        var gasto = AGasto(await ColaEjecuciones.LeerGastoAsync(db, _reloj.AhoraUtc, cancelacion));
        var enCurso = await Consulta(db).Where(e => e.Estado == EstadoEjecucion.EnCurso).OrderBy(e => e.Id).FirstOrDefaultAsync(cancelacion);
        var enCola = await db.EjecucionesAgente.CountAsync(e => e.Estado == EstadoEjecucion.EnCola, cancelacion);
        return new EstadoAgentesDto(disponibles, disponibles ? null : motivoNoDisponibles,
            version, _opciones.VersionProbada, version is not null && version != _opciones.VersionProbada,
            gasto, enCurso is null ? null : (await ADtosAsync(db, [enCurso], cancelacion))[0], enCola,
            _guardia.LlevaLaCola, _guardia.LlevaLaCola ? null : _guardia.Motivo);
    }

    private GastoHoyDto AGasto(GastoActual gasto)
    {
        var tope = _opciones.TopeGastoDiarioUsd;
        return new GastoHoyDto(gasto.Dia.Dia, gasto.Dia.Gastado, gasto.Reservado, tope,
            Math.Max(0m, tope - gasto.Dia.Gastado - gasto.Reservado), gasto.Dia.Ejecuciones);
    }

    private static IQueryable<EjecucionAgente> Consulta(AppDbContext db) =>
        db.EjecucionesAgente.AsNoTracking().Include(e => e.Candidatura).ThenInclude(c => c!.Empresa);

    /// <summary>
    /// El último AnalizarEncaje que terminó bien para la candidatura (el de id más alto), o null si no hay ninguno. Es el que
    /// dice si la oferta está cerrada (<see cref="EstadoOfertaDe"/>) y si se leyó (<see cref="OfertaLeidaDe"/>).
    /// </summary>
    internal static Task<EjecucionAgente?> UltimoAnalisisAsync(AppDbContext db, int candidaturaId, CancellationToken cancelacion = default) =>
        db.EjecucionesAgente.AsNoTracking()
            .Where(e => e.CandidaturaId == candidaturaId && e.Tarea == TareaAgente.AnalizarEncaje && e.Estado == EstadoEjecucion.Ok)
            .OrderByDescending(e => e.Id).FirstOrDefaultAsync(cancelacion);

    /// <summary>
    /// El <c>estadoOferta</c> que AnalizarEncaje deja en su <c>ResultadoJson</c> (<see cref="AnalisisEncajeGuardado"/>);
    /// null en otras tareas, si no lo hay o si no se entiende.
    /// </summary>
    internal static EstadoOferta? EstadoOfertaDe(EjecucionAgente e) =>
        DelAnalisis<EstadoOferta>(e, "estadoOferta", estado => estado.ValueKind == JsonValueKind.String
            ? Enum.GetValues<EstadoOferta>().Where(v => v.ToString() == estado.GetString()).Cast<EstadoOferta?>().FirstOrDefault()
            : null);

    /// <summary>
    /// El <c>ofertaLeida</c> que AnalizarEncaje deja en su <c>ResultadoJson</c> (<see cref="AnalisisEncajeGuardado"/>): si el
    /// texto de la oferta llegó al prompt. Null en otras tareas, si no lo hay o si no se entiende, y si no se llegó a analizar
    /// (la oferta estaba cerrada o no hay encaje): pegar la oferta y volver a analizar no serviría de nada.
    /// </summary>
    internal static bool? OfertaLeidaDe(EjecucionAgente e) =>
        EstadoOfertaDe(e) == EstadoOferta.Cerrada
        || DelAnalisis<bool>(e, "encaje", encaje => encaje.ValueKind == JsonValueKind.String ? true : null) is null
            ? null
            : DelAnalisis<bool>(e, "ofertaLeida", leida => leida.ValueKind is JsonValueKind.True or JsonValueKind.False ? leida.GetBoolean() : null);

    /// <summary>La propiedad <paramref name="nombre"/> del <c>ResultadoJson</c> de un AnalizarEncaje, leída con <paramref name="leer"/>; null si no está.</summary>
    private static T? DelAnalisis<T>(EjecucionAgente e, string nombre, Func<JsonElement, T?> leer) where T : struct
    {
        if (e.Tarea != TareaAgente.AnalizarEncaje || string.IsNullOrWhiteSpace(e.ResultadoJson)) return null;
        try
        {
            using var json = JsonDocument.Parse(e.ResultadoJson);
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty(nombre, out var valor)
                ? leer(valor)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<List<EjecucionAgenteDto>> ADtosAsync(AppDbContext db, List<EjecucionAgente> ejecuciones, CancellationToken cancelacion)
    {
        var ids = ejecuciones.Select(e => (int?)e.Id).ToList();
        var rastreos = await db.Rastreos.AsNoTracking()
            .Where(r => ids.Contains(r.EjecucionAgenteId))
            .Select(r => new { r.Id, r.EjecucionAgenteId })
            .ToListAsync(cancelacion);
        var rastreoDe = rastreos.GroupBy(r => r.EjecucionAgenteId!.Value).ToDictionary(g => g.Key, g => g.Min(r => r.Id));
        var conManejador = ejecuciones.Select(e => e.Tarea).Distinct().ToDictionary(t => t, _cola.TieneManejador);

        return ejecuciones.Select(e => new EjecucionAgenteDto(
            e.Id, e.Tarea, e.Estado, e.Espera, e.QuienBloquea,
            e.FechaAlta, e.Inicio, e.Fin,
            e.PresupuestoUsd, e.TiempoMaximoSegundos, e.CosteUsd,
            CosteEstimado: e.EsTerminal && e.CosteUsd is null && e.Inicio is not null,
            e.Resumen, e.Error, e.RegistroCambiado, e.PerfilCambiado,
            e.CandidaturaId,
            e.Candidatura is { } c ? new CandidaturaBreveDto(c.Id, c.Empresa.Nombre, c.Puesto, c.Estado, c.Enlace) : null,
            rastreoDe.TryGetValue(e.Id, out var rastreo) ? rastreo : null,
            EstadoOfertaDe(e),
            PuedeCancelar: e.Estado == EstadoEjecucion.EnCola || (e.Estado == EstadoEjecucion.EnCurso && !e.CancelacionPedida),
            // Un paso de una preparación se reintenta desde la preparación, no suelto (ColaEjecuciones.ReintentarAsync lo rechaza).
            // MejorarPerfil, tampoco con editar el perfil apagado (no se podrían guardar sus propuestas). ResponderFormulario,
            // nunca: sus preguntas solo estaban en memoria (se pegan otra vez en la hoja).
            PuedeReintentar: e.Estado is EstadoEjecucion.Error or EstadoEjecucion.Cancelada && conManejador[e.Tarea] && e.PreparacionId is null
                && (e.Tarea != TareaAgente.MejorarPerfil || _opciones.EditarPerfil) && e.Tarea != TareaAgente.ResponderFormulario)).ToList();
    }
}
