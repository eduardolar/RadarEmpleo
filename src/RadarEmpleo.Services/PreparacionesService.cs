using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Services;

/// <summary>Lo de la configuración que necesitan las preparaciones (Services no referencia a Api).</summary>
/// <param name="NombreArchivos">El valor de <c>Preparacion:NombreArchivos</c>: la persona de los nombres de los CV y cartas.</param>
public sealed record OpcionesPreparacion(string? NombreArchivos);

/// <summary>
/// Los códigos fijos de los 409 de las preparaciones (la extensión <c>codigo</c> del ProblemDetails): el front decide con
/// ellos qué hacer sin leer el texto, que va en <c>detail</c>.
/// </summary>
public static class CodigosPreparacion
{
    /// <summary>Ya hay una en marcha para la candidatura: el 409 lleva además <c>preparacionActivaId</c>.</summary>
    public const string Activa = "PreparacionActiva";
    public const string CandidaturaNoDetectada = "CandidaturaNoDetectada";
    public const string OfertaCerrada = "OfertaCerrada";
    public const string SinAnalisisEncaje = "SinAnalisisEncaje";
    public const string SinCarpetaCurriculum = "SinCarpetaCurriculum";
    public const string SinNombreArchivos = "SinNombreArchivos";
    public const string SinCvPartida = "SinCvPartida";
    /// <summary>Cancelar una que ya ha terminado.</summary>
    public const string NoActiva = "PreparacionNoActiva";
    /// <summary>Reintentar una que no está en Error ni en ConFallos.</summary>
    public const string NoReintentable = "PreparacionNoReintentable";
    /// <summary>Ha cambiado entre medias (otra pestaña, el paso que termina): se vuelve a pedir.</summary>
    public const string Cambiada = "PreparacionCambiada";
    /// <summary>El paso no cabe en el tope de uso de la preparación (reintentar no se lo salta).</summary>
    public const string TopePreparacion = "TopePreparacion";
    public const string TopeDiario = "TopeDiario";
    /// <summary>Los agentes no pueden ponerse con ella ahora (otra ventana lleva la cola, todavía arrancando…).</summary>
    public const string AgentesNoDisponibles = "AgentesNoDisponibles";
}

/// <summary>
/// Preparaciones de CV y carta (F8) para la API: lo que propone el diálogo, pedir una, verlas, cancelar y reintentar. Los
/// pasos los lleva <see cref="OrquestadorPreparacion"/>; aquí solo se comprueba lo que se pide. Los métodos devuelven null
/// si la candidatura o la preparación no existen (404); los datos que no valen lanzan <see cref="ValidacionException"/>
/// (400) y lo que no se puede, <see cref="ReglaNegocioException"/> con su código de <see cref="CodigosPreparacion"/> (409).
/// </summary>
public sealed partial class PreparacionesService(IDbContextFactory<AppDbContext> factory, IClock reloj, OrquestadorPreparacion orquestador,
    ILectorCurriculum lector, RutasCurriculum rutas, OpcionesPreparacion opciones)
{
    public const string CampoRutaCvPartida = "rutaCvPartida";

    public const string MensajeActiva = "Ya se están preparando el CV y la carta de esta candidatura.";
    public const string MensajeNoDetectada = "Solo se pueden preparar el CV y la carta de una candidatura que está en Detectada.";
    public const string MensajeOfertaCerrada = "La oferta ya no está publicada, así que no merece la pena preparar el CV.";
    public const string MensajeSinAnalisis = "Antes hay que analizar el encaje de esta oferta.";
    public const string MensajeSinCvPartida = "No hay ningún CV en Word (.docx) en Curriculum del que partir.";
    public const string MensajeCvNoOfrecido = "Elige como punto de partida uno de los CV que propone la app.";
    public const string MensajeNoActiva = "Esta preparación ya ha terminado: no hay nada que cancelar.";
    public const string MensajeNoReintentable = "Solo se puede reintentar una preparación que ha fallado o ha quedado con fallos.";

    /// <summary>Lo que va en el sitio de la persona en los nombres previstos si falta en la configuración.</summary>
    public const string MarcadorPersona = "Persona";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    [GeneratedRegex("[A-Za-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex Palabras();

    /// <summary>Lo que se puede elegir en el diálogo y si se puede pedir ahora. Null si la candidatura no existe.</summary>
    public async Task<OpcionesPreparacionDto?> OpcionesAsync(int candidaturaId, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var situacion = await SituacionAsync(db, candidaturaId, cancelacion);
        if (situacion is null) return null;
        var s = situacion.Value;
        return new OpcionesPreparacionDto(s.Impedimento is null, s.Impedimento?.Message, s.Cvs.Select(c => c.Dto).ToList(),
            s.Cvs.FirstOrDefault()?.Dto.RutaRelativa, s.Stack, s.Cvs.FirstOrDefault()?.ConCarta ?? false, s.EncajeAnalizado,
            s.ActivaId, s.Nombres);
    }

    /// <summary>
    /// Crea la preparación (en cola) y encola su primer paso. Null si la candidatura no existe. Si el paso no se puede
    /// encolar (tope de hoy…), la preparación se borra: no queda nada a medias.
    /// </summary>
    /// <exception cref="ValidacionException">El stack no vale o el CV no es uno de los que se ofrecen.</exception>
    /// <exception cref="ReglaNegocioException">No se puede preparar ahora (ver <see cref="CodigosPreparacion"/>).</exception>
    public async Task<PreparacionDto?> PrepararAsync(int candidaturaId, PrepararCandidaturaRequest peticion, CancellationToken cancelacion = default)
    {
        var stack = NombresCandidatura.Stack(peticion.Stack?.Trim());
        int id;
        await using (var db = await factory.CreateDbContextAsync(cancelacion))
        {
            var situacion = await SituacionAsync(db, candidaturaId, cancelacion);
            if (situacion is null) return null;
            var s = situacion.Value;
            if (s.Impedimento is { } impedimento) throw impedimento;
            var cv = s.Cvs.FirstOrDefault(c => c.Dto.RutaRelativa == peticion.RutaCvPartida)
                ?? throw new ValidacionException(MensajeCvNoOfrecido, CampoRutaCvPartida);

            var ahora = reloj.AhoraUtc;
            var preparacion = Preparacion.Nueva(candidaturaId, cv.Dto.RutaRelativa, stack, peticion.ConCarta, CarpetasSemana.Nombre(ahora), ahora);
            db.Preparaciones.Add(preparacion);
            try
            {
                await db.SaveChangesAsync(cancelacion);
            }
            catch (DbUpdateException error) when (ErroresBaseDatos.EsViolacionUnica(error, out _))
            {
                // Otra petición ha creado la suya entre medias (doble clic, otra pestaña).
                throw Activa(await ActivaIdAsync(candidaturaId, cancelacion));
            }
            id = preparacion.Id;
        }

        try
        {
            await orquestador.EmpezarAsync(id, cancelacion);
        }
        catch (ReglaNegocioException error)
        {
            await using var db = await factory.CreateDbContextAsync(CancellationToken.None);
            await db.Preparaciones.Where(p => p.Id == id && !db.EjecucionesAgente.Any(e => e.PreparacionId == id))
                .ExecuteDeleteAsync(CancellationToken.None);
            throw ConCodigo(error);
        }
        return await ObtenerAsync(id, cancelacion);
    }

    public async Task<PreparacionDto?> ObtenerAsync(int id, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var preparacion = await Consulta(db).FirstOrDefaultAsync(p => p.Id == id, cancelacion);
        return preparacion is null ? null : ADto(preparacion);
    }

    /// <summary>Las de la candidatura, de la más nueva a la más vieja. Null si la candidatura no existe.</summary>
    public async Task<List<PreparacionDto>?> ListarAsync(int candidaturaId, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        if (!await db.Candidaturas.AnyAsync(c => c.Id == candidaturaId, cancelacion)) return null;
        var preparaciones = await Consulta(db).Where(p => p.CandidaturaId == candidaturaId).OrderByDescending(p => p.Id).ToListAsync(cancelacion);
        return preparaciones.Select(ADto).ToList();
    }

    /// <summary>La deja Cancelada y corta su paso. Null si no existe.</summary>
    /// <exception cref="ReglaNegocioException">Ya ha terminado (<see cref="CodigosPreparacion.NoActiva"/>) o ha cambiado entre medias.</exception>
    public async Task<PreparacionDto?> CancelarAsync(int id, CancellationToken cancelacion = default)
    {
        if (await LeerAsync(id, cancelacion) is not { } preparacion) return null;
        if (!preparacion.EsActiva) throw new ReglaNegocioException(MensajeNoActiva, CodigosPreparacion.NoActiva);
        try
        {
            if (await orquestador.CancelarAsync(id, cancelacion) is null) return null;
        }
        catch (ReglaNegocioException error)
        {
            // Ha terminado justo ahora: para Eduardo es lo mismo que si ya estuviera terminada.
            throw error.Message == ColaEjecuciones.MensajePreparacionTerminada
                ? new ReglaNegocioException(MensajeNoActiva, CodigosPreparacion.NoActiva)
                : ConCodigo(error);
        }
        return await ObtenerAsync(id, cancelacion);
    }

    /// <summary>
    /// En Error repite el paso que falló; en ConFallos pide una corrección más. Nunca se salta el tope de uso de la
    /// preparación. Null si no existe.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No está en Error ni en ConFallos, no cabe en un tope, hay otra en marcha
    /// para la candidatura o no se puede encolar.</exception>
    public async Task<PreparacionDto?> ReintentarAsync(int id, CancellationToken cancelacion = default)
    {
        if (await LeerAsync(id, cancelacion) is not { } preparacion) return null;
        if (!preparacion.PuedeReintentar) throw new ReglaNegocioException(MensajeNoReintentable, CodigosPreparacion.NoReintentable);
        try
        {
            if (await orquestador.ReintentarAsync(id, cancelacion) is null) return null;
        }
        catch (DbUpdateException error) when (ErroresBaseDatos.EsViolacionUnica(error, out _))
        {
            // Mientras estaba en reposo se ha pedido otra para la misma candidatura.
            throw Activa(await ActivaIdAsync(preparacion.CandidaturaId, cancelacion));
        }
        catch (ReglaNegocioException error)
        {
            throw ConCodigo(error);
        }
        return await ObtenerAsync(id, cancelacion);
    }

    // ---------------------------------------------------------------- lo que se puede preparar

    /// <summary>Un CV de partida con el stack de su nombre (si es de la persona configurada) y si su carta está al lado.</summary>
    private sealed record CvOfrecido(CvPartidaDto Dto, string? Stack, bool ConCarta);

    /// <summary>Cómo está la candidatura para prepararla; null si no existe.</summary>
    /// <param name="Impedimento">El 409 que daría pedirla ahora, o null si se puede.</param>
    private readonly record struct Situacion(ReglaNegocioException? Impedimento, IReadOnlyList<CvOfrecido> Cvs, string? Stack,
        bool EncajeAnalizado, int? ActivaId, NombresPrevistosDto Nombres);

    private async Task<Situacion?> SituacionAsync(AppDbContext db, int candidaturaId, CancellationToken cancelacion)
    {
        var candidatura = await db.Candidaturas.AsNoTracking().Include(c => c.Empresa).FirstOrDefaultAsync(c => c.Id == candidaturaId, cancelacion);
        if (candidatura is null) return null;

        var activaId = await ActivaIdAsync(candidaturaId, cancelacion);
        var encajeAnalizado = candidatura.Encaje != Encaje.SinValorar && !string.IsNullOrWhiteSpace(candidatura.Analisis);
        var ultimoAnalisis = await db.EjecucionesAgente.AsNoTracking()
            .Where(e => e.CandidaturaId == candidaturaId && e.Tarea == TareaAgente.AnalizarEncaje && e.Estado == EstadoEjecucion.Ok)
            .OrderByDescending(e => e.Id).FirstOrDefaultAsync(cancelacion);
        var ofertaCerrada = ultimoAnalisis is not null && AgentesService.EstadoOfertaDe(ultimoAnalisis) == EstadoOferta.Cerrada;

        var persona = PersonaConfigurada();
        var semana = CarpetasSemana.Nombre(reloj.AhoraUtc);
        IReadOnlyList<ArchivoDisponible> archivos = rutas.HayCarpeta ? lector.LeerDocumentosDisponibles() : [];
        var cvs = CvsPartida(archivos, persona);
        var stack = StackSugerido(cvs, candidatura.Puesto);
        // El sugerido (el más nuevo con ese stack, o el más nuevo si no hay stack) va primero.
        var sugerido = cvs.FirstOrDefault(c => stack is not null && string.Equals(c.Stack, stack, StringComparison.OrdinalIgnoreCase)) ?? cvs.FirstOrDefault();
        if (sugerido is not null) cvs = [sugerido, .. cvs.Where(c => c != sugerido)];

        var existentes = archivos.Where(a => a.Carpeta == $"{RutasCurriculum.CarpetaCandidaturas}/{semana}").Select(a => a.NombreArchivo);
        var juego = NombresCandidatura.Elegir(persona ?? MarcadorPersona, stack ?? OpcionesPreparacionDto.MarcadorStack,
            candidatura.Empresa.Nombre, conCarta: true, existentes);

        ReglaNegocioException? impedimento = activaId is not null ? Activa(activaId)
            : (candidatura.Estado != EstadoCandidatura.Detectada ? new(MensajeNoDetectada, CodigosPreparacion.CandidaturaNoDetectada)
            : ofertaCerrada ? new(MensajeOfertaCerrada, CodigosPreparacion.OfertaCerrada)
            : !encajeAnalizado ? new(MensajeSinAnalisis, CodigosPreparacion.SinAnalisisEncaje)
            : !rutas.HayCarpeta ? new(RutasCurriculum.MensajeSinCarpeta, CodigosPreparacion.SinCarpetaCurriculum)
            : persona is null ? new(NombresCandidatura.MensajeSinPersona, CodigosPreparacion.SinNombreArchivos)
            : cvs.Count == 0 ? new(MensajeSinCvPartida, CodigosPreparacion.SinCvPartida)
            : null);
        return new Situacion(impedimento, cvs, stack, encajeAnalizado, activaId,
            new NombresPrevistosDto(semana, juego.Cv, juego.Carta!));
    }

    /// <summary>La que está en marcha para la candidatura (solo puede haber una), o null.</summary>
    private async Task<int?> ActivaIdAsync(int candidaturaId, CancellationToken cancelacion)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        return await db.Preparaciones.Where(p => p.CandidaturaId == candidaturaId && Preparacion.EstadosActivos.Contains(p.Estado))
            .Select(p => (int?)p.Id).FirstOrDefaultAsync(cancelacion);
    }

    /// <summary>El 409 de una que ya está en marcha, con su id en <c>preparacionActivaId</c> si se sabe.</summary>
    private static ReglaNegocioException Activa(int? id) => new(MensajeActiva, CodigosPreparacion.Activa)
    {
        Extensiones = id is { } activa ? new Dictionary<string, object?> { ["preparacionActivaId"] = activa } : null
    };

    /// <summary>La persona de los nombres, o null si falta en la configuración o no tiene la forma esperada.</summary>
    private string? PersonaConfigurada()
    {
        try
        {
            return NombresCandidatura.Persona(opciones.NombreArchivos);
        }
        catch (ReglaNegocioException)
        {
            return null;
        }
    }

    /// <summary>
    /// Los «CV_*.docx» que se pueden vincular (ya validados por <see cref="RutaSegura"/>), del más nuevo al más viejo. Con
    /// la persona, el stack es la palabra que sigue a «CV_&lt;Persona&gt;_» y la carta, la
    /// «Carta_Presentacion_&lt;Persona&gt;_&lt;lo demás&gt;.docx» de la misma carpeta.
    /// </summary>
    private static List<CvOfrecido> CvsPartida(IReadOnlyList<ArchivoDisponible> archivos, string? persona)
    {
        var nombres = archivos.Select(a => $"{a.Carpeta}/{a.NombreArchivo}").ToHashSet(StringComparer.OrdinalIgnoreCase);
        return archivos
            .Where(a => a.NombreArchivo.StartsWith("CV_", StringComparison.OrdinalIgnoreCase)
                && a.NombreArchivo.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(a => a.FechaModificacion).ThenBy(a => a.RutaRelativa, StringComparer.Ordinal)
            .Select(a =>
            {
                string? stack = null;
                var conCarta = false;
                var prefijo = $"CV_{persona}_";
                if (persona is not null && a.NombreArchivo.StartsWith(prefijo, StringComparison.OrdinalIgnoreCase))
                {
                    var resto = Path.GetFileNameWithoutExtension(a.NombreArchivo)[prefijo.Length..].Split('_', 2);
                    if (resto.Length == 2 && Palabras().Match(resto[0]) is { Success: true } m && m.Length == resto[0].Length
                        && resto[0].Length <= NombresCandidatura.LargoStack)
                    {
                        stack = resto[0];
                        conCarta = nombres.Contains($"{a.Carpeta}/Carta_Presentacion_{persona}_{resto[1]}.docx");
                    }
                }
                return new CvOfrecido(new CvPartidaDto(a.RutaRelativa, a.NombreArchivo, a.Carpeta, a.FechaModificacion), stack, conCarta);
            })
            .ToList();
    }

    /// <summary>El stack de algún CV que sale como palabra en el puesto («NET» en «Desarrollador .NET»); el del más nuevo.</summary>
    private static string? StackSugerido(IReadOnlyList<CvOfrecido> cvs, string puesto)
    {
        var palabras = Palabras().Matches(puesto).Select(m => m.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return cvs.Select(c => c.Stack).FirstOrDefault(s => s is not null && palabras.Contains(s));
    }

    // ---------------------------------------------------------------- auxiliares

    /// <summary>
    /// Los 409 de la cola y del orquestador, con su código: los topes, «ha cambiado entre medias» y, el resto, que los
    /// agentes no pueden ahora. Si ya trae código, tal cual.
    /// </summary>
    private static ReglaNegocioException ConCodigo(ReglaNegocioException error)
    {
        if (error.Codigo is not null) return error;
        var codigo = error.Message switch
        {
            MensajesEjecucion.TopePreparacion => CodigosPreparacion.TopePreparacion,
            MensajesEjecucion.TopeDiario => CodigosPreparacion.TopeDiario,
            MensajeNoReintentable => CodigosPreparacion.NoReintentable,
            RutasCurriculum.MensajeSinCarpeta => CodigosPreparacion.SinCarpetaCurriculum,
            ColaEjecuciones.MensajePreparacionTerminada or ColaEjecuciones.MensajeOtroPaso
                or OrquestadorPreparacion.MensajePasoEnMarcha or OrquestadorPreparacion.MensajeCambiada => CodigosPreparacion.Cambiada,
            _ => CodigosPreparacion.AgentesNoDisponibles
        };
        return new ReglaNegocioException(error.Message, codigo);
    }

    private async Task<Preparacion?> LeerAsync(int id, CancellationToken cancelacion)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        return await db.Preparaciones.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, cancelacion);
    }

    private static IQueryable<Preparacion> Consulta(AppDbContext db) =>
        db.Preparaciones.AsNoTracking().Include(p => p.Documentos.OrderBy(d => d.Id));

    private PreparacionDto ADto(Preparacion p)
    {
        var informe = Leer<InformeGuardado>(p.InformeRevisorJson);
        return new PreparacionDto(
            p.Id, p.CandidaturaId, p.Estado, p.EsActiva, p.Paso, p.Vuelta, p.VueltasMaximas,
            p.CvPartidaRuta, p.Stack, p.ConCarta, p.CarpetaSemana,
            p.Veredicto, p.AceptadaPorEduardo,
            informe?.Fallos?.OfType<FalloPreparacionDto>().Select(f => f with { Cita = string.IsNullOrEmpty(f.Cita) ? null : f.Cita }).ToList() ?? [],
            p.FallosDeReglas, Frases(informe?.Sugerencias),
            Frases(Leer<List<string?>>(p.CambiosJson)), Frases(Leer<List<string?>>(p.PuentesJson)), Frases(Leer<List<string?>>(p.DudasJson)),
            p.Documentos.Select(d => DocumentosService.ADto(d, rutas)).ToList(),
            p.CosteUsd, p.Error, p.EstadoAlFallar,
            p.FechaAlta, p.Inicio, p.FechaEstado, p.Fin,
            p.PuedeCancelar, p.PuedeReintentar, p.PuedeUsarIgualmente);
    }

    /// <summary>El informe de la última revisión como lo guardan Redactar y Revisar: <c>{"fallos":[…],"sugerencias":[…]}</c>.</summary>
    private sealed record InformeGuardado(List<FalloPreparacionDto?>? Fallos, List<string?>? Sugerencias);

    private static List<string> Frases(List<string?>? frases) => frases?.OfType<string>().ToList() ?? [];

    /// <summary>Lo guardado en JSON, o null si no hay o no se entiende (nunca tumba la respuesta).</summary>
    private static T? Leer<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
