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
public sealed record OpcionesPreparacion(string? NombreArchivos)
{
    /// <summary>El aviso al arrancar en Local sin <c>Preparacion:NombreArchivos</c>: dice qué se pierde.</summary>
    public const string AvisoSinNombre = "Preparacion:NombreArchivos está vacío: los documentos de la ficha enseñan el nombre " +
        "de archivo entero (con el de la persona), al buscar los CV de una empresa el nombre de la persona cuenta como si fuera " +
        "de la empresa, y no se pueden preparar CV ni cartas. Ponlo en appsettings.Local.json (por ejemplo, «Nombre_Apellido»).";

    public bool Configurado => !string.IsNullOrWhiteSpace(NombreArchivos);
}

/// <summary>
/// Preparaciones de CV y carta (F8) para la API: lo que propone el diálogo, pedir una, verlas, cancelar, reintentar y
/// volver a revisar. Los pasos los lleva <see cref="OrquestadorPreparacion"/>; aquí solo se comprueba lo que se pide. Los
/// métodos devuelven null si la candidatura o la preparación no existen (404); los datos que no valen lanzan
/// <see cref="ValidacionException"/> (400) y lo que no se puede, <see cref="ReglaNegocioException"/> con su código de
/// <see cref="CodigosPreparacion"/> (409).
/// </summary>
public sealed partial class PreparacionesService(IDbContextFactory<AppDbContext> factory, IClock reloj, OrquestadorPreparacion orquestador,
    ILectorCurriculum lector, RutasCurriculum rutas, OpcionesPreparacion opciones, PublicadorPreparacion publicador,
    OpcionesEjecutor ejecutor)
{
    public const string CampoRutaCvPartida = "rutaCvPartida", CampoConCarta = "conCarta";

    public const string MensajeActiva = "Ya se están preparando el CV y la carta de esta candidatura.";
    public const string MensajeNoDetectada = "Solo se pueden preparar el CV y la carta de una candidatura que está en Detectada.";
    public const string MensajeOfertaCerrada = "La oferta ya no está publicada, así que no merece la pena preparar el CV.";
    public const string MensajeSinAnalisis = "Antes hay que analizar el encaje de esta oferta.";
    public const string MensajeSinCvPartida = "No hay ningún CV en Word (.docx) en Curriculum del que partir.";
    public const string MensajeCvNoOfrecido = "Elige como punto de partida uno de los CV que propone la app.";
    public const string MensajeSinCarta = "Este CV no tiene su carta al lado: desmarca la carta o elige otro CV.";
    public const string MensajeCvsIlegibles = "No se ha podido leer la carpeta Curriculum para buscar los CV. Vuelve a intentarlo en un momento.";
    public const string MensajeNoActiva = "Esta preparación ya ha terminado: no hay nada que cancelar.";
    public const string MensajeNoUltima = "Solo se puede volver a revisar la última preparación de la candidatura.";
    public const string MensajeCandidaturaNoRevisable =
        "Solo se puede volver a revisar mientras la candidatura está en Detectada o en Preparada.";
    /// <summary>
    /// Con un envío que ocupa (<see cref="Envio.EstadosQueOcupan"/>): por correo o, desde la F10a, por el portal de la oferta.
    /// Solo se pueden descartar el borrador del correo (EsperaTuOk) y la solicitud por el portal que aún no se ha hecho
    /// (LoTerminasTu, <see cref="Envio.PuedeCancelar"/>); uno en marcha o que ya ha salido no deja volver a revisar.
    /// </summary>
    public const string MensajeEnvioActivo =
        "Esta candidatura ya tiene un envío preparado, en marcha o hecho (por correo o por el portal de la oferta): para " +
        "volver a revisar, descarta antes el borrador del correo o la solicitud por el portal. Si ya se está enviando o ha " +
        "salido, no se puede.";
    public const string MensajeCorregidaAMano =
        "Has corregido a mano el CV o la carta de esta preparación: el revisor no vería tu corrección, porque revisa los " +
        "documentos que preparó la app. Para revisarla otra vez, empieza otra preparación.";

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
        if (await SituacionAsync(db, candidaturaId, cancelacion) is not { } s) return null;
        var sugerido = s.Cvs.FirstOrDefault();
        return new OpcionesPreparacionDto(s.Impedimento is null, s.Impedimento?.Message, s.Cvs.Select(c => c.Dto).ToList(),
            sugerido?.Dto.RutaRelativa, s.Stack, sugerido?.Dto.TieneCarta ?? false, s.EncajeAnalizado, s.ActivaId, s.Nombres);
    }

    /// <summary>
    /// Crea la preparación (en cola) y encola su primer paso. Null si la candidatura no existe. Si el paso no se puede
    /// encolar, por lo que sea, la preparación se borra: no queda nada a medias.
    /// </summary>
    /// <exception cref="ValidacionException">El stack no vale, el CV no es uno de los que se ofrecen o se pide carta y el CV
    /// no tiene la suya al lado.</exception>
    /// <exception cref="ReglaNegocioException">No se puede preparar ahora (ver <see cref="CodigosPreparacion"/>).</exception>
    public async Task<PreparacionDto?> PrepararAsync(int candidaturaId, PrepararCandidaturaRequest peticion, CancellationToken cancelacion = default)
    {
        var stack = NombresCandidatura.Stack(peticion.Stack?.Trim());
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        if (await SituacionAsync(db, candidaturaId, cancelacion) is not { } s) return null;
        if (s.Impedimento is { } impedimento) throw impedimento;
        var cv = s.Cvs.FirstOrDefault(c => c.Dto.RutaRelativa == peticion.RutaCvPartida)
            ?? throw new ValidacionException(MensajeCvNoOfrecido, CampoRutaCvPartida);
        if (peticion.ConCarta && !cv.Dto.TieneCarta) throw new ValidacionException(MensajeSinCarta, CampoConCarta);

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
            throw await ActivaOCambiadaAsync(db, candidaturaId, cancelacion);
        }

        var id = preparacion.Id;
        try
        {
            await orquestador.EmpezarAsync(id, cancelacion);
        }
        catch (Exception error)
        {
            // Sin su paso en la cola nadie la llevaría: se borra (si no llegó a tener ninguna ejecución) y sigue el error.
            await db.Preparaciones.Where(p => p.Id == id && !db.EjecucionesAgente.Any(e => e.PreparacionId == id))
                .ExecuteDeleteAsync(CancellationToken.None);
            if (error is ReglaNegocioException regla) throw ConCodigo(regla);
            throw;
        }
        return await ObtenerAsync(db, id, cancelacion);
    }

    public async Task<PreparacionDto?> ObtenerAsync(int id, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        return await ObtenerAsync(db, id, cancelacion);
    }

    /// <summary>Las de la candidatura, de la más nueva a la más vieja. Null si la candidatura no existe.</summary>
    public async Task<List<PreparacionDto>?> ListarAsync(int candidaturaId, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        if (!await db.Candidaturas.AnyAsync(c => c.Id == candidaturaId, cancelacion)) return null;
        var preparaciones = await Consulta(db).Where(p => p.CandidaturaId == candidaturaId).OrderByDescending(p => p.Id).ToListAsync(cancelacion);
        return preparaciones.Select(ADto).ToList();
    }

    /// <summary>
    /// Las activas de todas las candidaturas (<see cref="Preparacion.EstadosActivos"/>: en cola o trabajando), de la más
    /// nueva a la más vieja. Como mucho hay una por candidatura.
    /// </summary>
    public async Task<List<PreparacionDto>> ListarActivasAsync(CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var preparaciones = await Consulta(db).Where(p => Preparacion.EstadosActivos.Contains(p.Estado)).OrderByDescending(p => p.Id)
            .ToListAsync(cancelacion);
        return preparaciones.Select(ADto).ToList();
    }

    /// <summary>La deja Cancelada y corta su paso. Null si no existe.</summary>
    /// <exception cref="ReglaNegocioException">Ya ha terminado (<see cref="CodigosPreparacion.NoActiva"/>) o ha cambiado entre medias.</exception>
    public async Task<PreparacionDto?> CancelarAsync(int id, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        if (await db.Preparaciones.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, cancelacion) is not { } preparacion) return null;
        if (!preparacion.EsActiva) throw new ReglaNegocioException(MensajeNoActiva, CodigosPreparacion.NoActiva);
        try
        {
            if (await orquestador.CancelarAsync(id, cancelacion) is null) return null;
        }
        catch (ReglaNegocioException error)
        {
            throw ConCodigo(error);
        }
        return await ObtenerAsync(db, id, cancelacion);
    }

    /// <summary>
    /// En Error repite el paso que falló; en ConFallos pide una corrección más. Antes mira lo mismo que al pedirla (la
    /// candidatura sigue en Detectada, la oferta abierta, con análisis, carpeta y persona). Nunca se salta el tope de uso
    /// de la preparación. Si falló al publicar unos documentos ya aprobados (<see cref="Preparacion.FalloAlPublicar"/>),
    /// solo los vuelve a publicar, como «Usarla igualmente»: sin Claude, sin gasto y sin mirar el tope. Null si no existe.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No está en Error ni en ConFallos, la candidatura ya no se puede preparar, no
    /// cabe en un tope, hay otra en marcha para la candidatura o no se puede encolar. Al volver a publicar, los de
    /// <see cref="UsarIgualmenteAsync"/> que no son de «Usarla igualmente».</exception>
    public async Task<PreparacionDto?> ReintentarAsync(int id, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        if (await db.Preparaciones.AsNoTracking().Include(p => p.Candidatura)
                .FirstOrDefaultAsync(p => p.Id == id, cancelacion) is not { } preparacion) return null;
        if (!preparacion.PuedeReintentar)
            throw new ReglaNegocioException(Preparacion.MensajeNoReintentable, CodigosPreparacion.NoReintentable);
        if (preparacion.FalloAlPublicar) return await PublicarAsync(id, p => p.ReintentarPublicacion(reloj.AhoraUtc), cancelacion);
        if (await ImpedimentoCandidaturaAsync(db, preparacion.Candidatura, PersonaConfigurada(), cancelacion) is { } impedimento)
            throw impedimento;
        try
        {
            if (await orquestador.ReintentarAsync(id, cancelacion) is null) return null;
        }
        catch (DbUpdateException error) when (ErroresBaseDatos.EsViolacionUnica(error, out _))
        {
            // Mientras estaba en reposo se ha pedido otra para la misma candidatura.
            throw await ActivaOCambiadaAsync(db, preparacion.CandidaturaId, cancelacion);
        }
        catch (ReglaNegocioException error)
        {
            throw ConCodigo(error);
        }
        return await ObtenerAsync(db, id, cancelacion);
    }

    /// <summary>
    /// «Volver a revisar»: en Lista o con fallos del revisor, revisa otra vez los documentos de su vuelta actual (solo
    /// Revisar, sin redactar ni corregir: <see cref="OrquestadorPreparacion.VolverARevisarAsync"/>), con el mismo tope de la
    /// preparación. Antes, en este orden: que se pueda por su estado, que sea la última de la candidatura (el correo adjunta
    /// la última Lista), que no se haya corregido a mano («Ya lo he corregido»: el revisor no vería la corrección y, con
    /// fallos, «Quedármela así» volvería a dejar como vigente el documento sin corregir), que la candidatura esté en
    /// Detectada o Preparada, que no tenga un envío que ocupe (preparado, en marcha o hecho, por correo o por el portal:
    /// adjunta estos documentos) y que sigan los documentos de la vuelta. No mira la oferta ni el análisis: ya se miraron
    /// al prepararla. Null si no existe.
    /// </summary>
    /// <exception cref="ReglaNegocioException"><see cref="CodigosPreparacion.NoRevisable"/>,
    /// <see cref="CodigosPreparacion.EnvioActivo"/> (con <c>envioActivoId</c>), <see cref="CodigosPreparacion.SinDocumentos"/>
    /// o los de la cola (agentes, carpeta Curriculum, topes, otra activa).</exception>
    public async Task<PreparacionDto?> VolverARevisarAsync(int id, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        if (await db.Preparaciones.AsNoTracking().Include(p => p.Candidatura)
                .FirstOrDefaultAsync(p => p.Id == id, cancelacion) is not { } preparacion) return null;
        if (!preparacion.PuedeVolverARevisar)
            throw new ReglaNegocioException(Preparacion.MensajeNoRevisable, CodigosPreparacion.NoRevisable);
        if (await db.Preparaciones.Where(p => p.CandidaturaId == preparacion.CandidaturaId).MaxAsync(p => p.Id, cancelacion) != id)
            throw new ReglaNegocioException(MensajeNoUltima, CodigosPreparacion.NoRevisable);
        if (InformePreparacion.Leer(preparacion.InformeRevisorJson)?.Corregidos is { Count: > 0 })
            throw new ReglaNegocioException(MensajeCorregidaAMano, CodigosPreparacion.NoRevisable);
        if (preparacion.Candidatura.Estado is not (EstadoCandidatura.Detectada or EstadoCandidatura.Preparada))
            throw new ReglaNegocioException(MensajeCandidaturaNoRevisable, CodigosPreparacion.NoRevisable);
        if (await db.Envios.Where(e => e.CandidaturaId == preparacion.CandidaturaId && Envio.EstadosQueOcupan.Contains(e.Estado))
                .OrderByDescending(e => e.Id).Select(e => (int?)e.Id).FirstOrDefaultAsync(cancelacion) is { } envioId)
            throw new ReglaNegocioException(MensajeEnvioActivo, CodigosPreparacion.EnvioActivo)
            {
                Extensiones = new Dictionary<string, object?> { ["envioActivoId"] = envioId }
            };
        if (FaltanDocumentos(preparacion) is { } falta) throw new ReglaNegocioException(falta, CodigosPreparacion.SinDocumentos);
        try
        {
            if (await orquestador.VolverARevisarAsync(id, cancelacion) is null) return null;
        }
        catch (DbUpdateException error) when (ErroresBaseDatos.EsViolacionUnica(error, out _))
        {
            // Mientras estaba en reposo se ha pedido otra para la misma candidatura.
            throw await ActivaOCambiadaAsync(db, preparacion.CandidaturaId, cancelacion);
        }
        catch (ReglaNegocioException error)
        {
            throw ConCodigo(error);
        }
        return await ObtenerAsync(db, id, cancelacion);
    }

    /// <summary>
    /// Por qué no se pueden revisar otra vez sus documentos (los que lee Revisar: las copias de partida y la propuesta de
    /// la vuelta actual), o null si están: la limpieza se ha llevado la carpeta o falta algo dentro. Desde ConFallos hacen
    /// falta además el .docx y el .pdf de la vuelta: si la revisión sale sin fallos, se publican (desde Lista ya lo están).
    /// </summary>
    private string? FaltanDocumentos(Preparacion preparacion)
    {
        var carpeta = new CarpetaPreparacion(ejecutor.CarpetaPreparaciones, preparacion.Id);
        if (!carpeta.Existe) return CarpetaPreparacion.MensajeBorrada;
        var tipos = preparacion.ConCarta ? new[] { TipoDocumento.CV, TipoDocumento.Carta } : [TipoDocumento.CV];
        var aPublicar = preparacion.Estado == EstadoPreparacion.ConFallos
            ? tipos.SelectMany(t => new[] { carpeta.Docx(preparacion.Vuelta, t), carpeta.Pdf(preparacion.Vuelta, t) })
            : [];
        return tipos.All(t => File.Exists(carpeta.Partida(t))) && aPublicar.All(File.Exists)
               && carpeta.LeerPropuesta(preparacion.Vuelta) is not null
            ? null : ManejadorRevisar.MensajeSinDocumentos;
    }

    /// <summary>
    /// «Usarla igualmente»: Eduardo da por buena una preparación con fallos del revisor (<see cref="Preparacion.UsarIgualmente"/>).
    /// Queda Lista y sus documentos se publican como con el veredicto Lista (<see cref="PublicadorPreparacion"/>). Null si no existe.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No está en ConFallos (<see cref="CodigosPreparacion.NoUsableIgualmente"/>), sus
    /// fallos son de las reglas de la app (<see cref="CodigosPreparacion.FallosDeReglas"/>), no se pueden dejar los documentos
    /// (<see cref="CodigosPreparacion.NoPublicada"/>, <see cref="CodigosPreparacion.SinCarpetaCurriculum"/>,
    /// <see cref="CodigosPreparacion.SinNombreArchivos"/>) o ha cambiado entre medias (<see cref="CodigosPreparacion.Cambiada"/>).</exception>
    public Task<PreparacionDto?> UsarIgualmenteAsync(int id, CancellationToken cancelacion = default) =>
        PublicarAsync(id, p => p.UsarIgualmente(reloj.AhoraUtc), cancelacion);

    /// <summary>Le aplica <paramref name="cambiar"/> y publica sus documentos (<see cref="PublicadorPreparacion"/>). Null si no existe.</summary>
    private async Task<PreparacionDto?> PublicarAsync(int id, Action<Preparacion> cambiar, CancellationToken cancelacion)
    {
        if (await publicador.PublicarAsync(id, p =>
            {
                cambiar(p);
                return true;
            }, cancelacion) is null)
            return null;
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        return await ObtenerAsync(db, id, cancelacion);
    }

    // ---------------------------------------------------------------- lo que se puede preparar

    /// <summary>Un CV de partida con el stack de su nombre (si es de la persona configurada).</summary>
    private sealed record CvOfrecido(CvPartidaDto Dto, string? Stack);

    /// <summary>Cómo está la candidatura para prepararla.</summary>
    /// <param name="Impedimento">El 409 que daría pedirla ahora, o null si se puede.</param>
    private readonly record struct Situacion(ReglaNegocioException? Impedimento, IReadOnlyList<CvOfrecido> Cvs, string? Stack,
        bool EncajeAnalizado, int? ActivaId, NombresPrevistosDto Nombres);

    /// <summary>Cómo está la candidatura para prepararla; null si no existe. Nunca lanza por los archivos de Curriculum.</summary>
    private async Task<Situacion?> SituacionAsync(AppDbContext db, int candidaturaId, CancellationToken cancelacion)
    {
        var candidatura = await db.Candidaturas.AsNoTracking().Include(c => c.Empresa).FirstOrDefaultAsync(c => c.Id == candidaturaId, cancelacion);
        if (candidatura is null) return null;

        var activaId = await ActivaIdAsync(db, candidaturaId, cancelacion);
        var persona = PersonaConfigurada();
        var semana = CarpetasSemana.Nombre(reloj.AhoraUtc);
        IReadOnlyList<ArchivoDisponible> archivos = [];
        var ilegibles = false;
        try
        {
            if (rutas.HayCarpeta) archivos = lector.LeerDocumentosDisponibles();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ilegibles = true;
        }
        var empresas = await db.Empresas.AsNoTracking().Select(e => e.Nombre).ToListAsync(cancelacion);
        var cvs = CvsPartida(archivos, persona, empresas);
        var stack = StackSugerido(cvs, candidatura.Puesto);
        // El sugerido (el más nuevo con ese stack, o el más nuevo si no hay stack) va primero.
        var sugerido = cvs.FirstOrDefault(c => stack is not null && string.Equals(c.Stack, stack, StringComparison.OrdinalIgnoreCase)) ?? cvs.FirstOrDefault();
        if (sugerido is not null) cvs = [sugerido, .. cvs.Where(c => c != sugerido)];

        var existentes = archivos.Where(a => a.Carpeta == $"{RutasCurriculum.CarpetaCandidaturas}/{semana}").Select(a => a.NombreArchivo).ToList();
        JuegoNombres Juego(IEnumerable<string> ocupados) =>
            NombresCandidatura.Previstos(persona ?? MarcadorPersona, stack, candidatura.Empresa.Nombre, conCarta: true, ocupados);
        JuegoNombres juego;
        ReglaNegocioException? sinNombre = null;
        try
        {
            juego = Juego(existentes);
        }
        catch (ReglaNegocioException error)
        {
            // Los 99 sufijos ocupados: se enseñan los nombres sin sufijo, pero no se puede preparar.
            sinNombre = new ReglaNegocioException(error.Message, CodigosPreparacion.SinNombreLibre);
            juego = Juego([]);
        }

        var impedimento = (activaId is { } activa ? Activa(activa) : null)
            ?? await ImpedimentoCandidaturaAsync(db, candidatura, persona, cancelacion)
            ?? (ilegibles ? new ReglaNegocioException(MensajeCvsIlegibles, CodigosPreparacion.CvsIlegibles) : null)
            ?? (cvs.Count == 0 ? new ReglaNegocioException(MensajeSinCvPartida, CodigosPreparacion.SinCvPartida) : null)
            ?? sinNombre;
        return new Situacion(impedimento, cvs, stack, EncajeAnalizado(candidatura), activaId,
            new NombresPrevistosDto(semana, juego.Cv, juego.Carta!));
    }

    /// <summary>La ficha tiene el encaje y el análisis, que es lo que lee el redactor.</summary>
    private static bool EncajeAnalizado(Candidatura c) => c.Encaje != Encaje.SinValorar && !string.IsNullOrWhiteSpace(c.Analisis);

    /// <summary>
    /// Lo que impide preparar la candidatura, al pedirla y al reintentar: no está en Detectada, la oferta está cerrada (según
    /// el último análisis del encaje), no tiene análisis, falta la carpeta Curriculum o la persona de los nombres. Null si nada.
    /// </summary>
    private async Task<ReglaNegocioException?> ImpedimentoCandidaturaAsync(AppDbContext db, Candidatura candidatura, string? persona,
        CancellationToken cancelacion)
    {
        if (candidatura.Estado != EstadoCandidatura.Detectada)
            return new(MensajeNoDetectada, CodigosPreparacion.CandidaturaNoDetectada);
        var ultimoAnalisis = await AgentesService.UltimoAnalisisAsync(db, candidatura.Id, cancelacion);
        if (ultimoAnalisis is not null && AgentesService.EstadoOfertaDe(ultimoAnalisis) == EstadoOferta.Cerrada)
            return new(MensajeOfertaCerrada, CodigosPreparacion.OfertaCerrada);
        if (!EncajeAnalizado(candidatura)) return new(MensajeSinAnalisis, CodigosPreparacion.SinAnalisisEncaje);
        if (!rutas.HayCarpeta) return new(RutasCurriculum.MensajeSinCarpeta, CodigosPreparacion.SinCarpetaCurriculum);
        return persona is null ? new(NombresCandidatura.MensajeSinPersona, CodigosPreparacion.SinNombreArchivos) : null;
    }

    /// <summary>La que está en marcha para la candidatura (solo puede haber una), o null.</summary>
    private static Task<int?> ActivaIdAsync(AppDbContext db, int candidaturaId, CancellationToken cancelacion) =>
        db.Preparaciones.Where(p => p.CandidaturaId == candidaturaId && Preparacion.EstadosActivos.Contains(p.Estado))
            .Select(p => (int?)p.Id).FirstOrDefaultAsync(cancelacion);

    /// <summary>El 409 de una que ya está en marcha, con su id en <c>preparacionActivaId</c>.</summary>
    private static ReglaNegocioException Activa(int id) => new(MensajeActiva, CodigosPreparacion.Activa)
    {
        Extensiones = new Dictionary<string, object?> { ["preparacionActivaId"] = id }
    };

    /// <summary>
    /// Tras chocar con el índice de «una activa por candidatura»: la que está en marcha o, si ya no hay ninguna (ha terminado
    /// entre medias), «ha cambiado: vuelve a intentarlo».
    /// </summary>
    private static async Task<ReglaNegocioException> ActivaOCambiadaAsync(AppDbContext db, int candidaturaId, CancellationToken cancelacion) =>
        await ActivaIdAsync(db, candidaturaId, cancelacion) is { } id
            ? Activa(id)
            : new ReglaNegocioException(OrquestadorPreparacion.MensajeCambiada, CodigosPreparacion.Cambiada);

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
    /// Los «CV_*.docx» que se pueden vincular (ya validados por <see cref="RutaSegura"/>), del más nuevo al más viejo, con su
    /// carta si está al lado (<see cref="NombresCandidatura.CartaDe"/>). Con la persona, el stack es la palabra que sigue a «CV_&lt;Persona&gt;_».
    /// </summary>
    private static List<CvOfrecido> CvsPartida(IReadOnlyList<ArchivoDisponible> archivos, string? persona, IReadOnlyList<string> empresas)
    {
        var porCarpeta = archivos.ToLookup(a => a.Carpeta, a => a.NombreArchivo);
        return archivos
            .Where(a => a.NombreArchivo.StartsWith("CV_", StringComparison.OrdinalIgnoreCase)
                && a.NombreArchivo.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(a => a.FechaModificacion).ThenBy(a => a.RutaRelativa, StringComparer.Ordinal)
            .Select(a =>
            {
                string? stack = null;
                var prefijo = $"CV_{persona}_";
                if (persona is not null && a.NombreArchivo.StartsWith(prefijo, StringComparison.OrdinalIgnoreCase))
                {
                    var resto = Path.GetFileNameWithoutExtension(a.NombreArchivo)[prefijo.Length..].Split('_', 2);
                    if (resto.Length == 2 && Palabras().Match(resto[0]) is { Success: true } m && m.Length == resto[0].Length
                        && resto[0].Length <= NombresCandidatura.LargoStack)
                        stack = resto[0];
                }
                var tieneCarta = NombresCandidatura.CartaDe(a.NombreArchivo, porCarpeta[a.Carpeta], persona, empresas) is not null;
                return new CvOfrecido(new CvPartidaDto(a.RutaRelativa, a.NombreArchivo, a.Carpeta, a.FechaModificacion, tieneCarta), stack);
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
    /// Los 409 de la cola y del orquestador ya traen su <see cref="CodigosPreparacion"/>; si alguno no lo trae (lo que no es
    /// de la preparación: la guardia de la cola de otra tarea…), es que los agentes no pueden ahora.
    /// </summary>
    private static ReglaNegocioException ConCodigo(ReglaNegocioException error) =>
        error.Codigo is not null ? error : new ReglaNegocioException(error.Message, CodigosPreparacion.AgentesNoDisponibles);

    private async Task<PreparacionDto?> ObtenerAsync(AppDbContext db, int id, CancellationToken cancelacion) =>
        await Consulta(db).FirstOrDefaultAsync(p => p.Id == id, cancelacion) is { } preparacion ? ADto(preparacion) : null;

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
            p.FallosDeReglas, Frases(informe?.Sugerencias), informe?.RevisarAMano?.OfType<AvisoAManoDto>().Where(a => !string.IsNullOrEmpty(a.Texto)).ToList() ?? [],
            Frases(Leer<List<string?>>(p.CambiosJson)), Frases(Leer<List<string?>>(p.PuentesJson)), Frases(Leer<List<string?>>(p.DudasJson)),
            p.Documentos.Select(d => DocumentosService.ADto(d, rutas)).ToList(),
            p.CosteUsd, p.Error, p.EstadoAlFallar,
            p.FechaAlta, p.Inicio, p.FechaEstado, p.Fin,
            p.PuedeCancelar, p.PuedeReintentar, p.PuedeUsarIgualmente,
            // Tras «Ya lo he corregido» la API daría 409 (el revisor no vería la corrección): no se ofrece.
            p.PuedeVolverARevisar && InformePreparacion.Leer(p.InformeRevisorJson)?.Corregidos is not { Count: > 0 },
            p.RevisandoOtraVez, p.RevisionCancelada ? null : p.AvisoRevision, p.RevisionCancelada);
    }

    /// <summary>
    /// El informe de la última revisión como lo guardan Redactar y Revisar:
    /// <c>{"fallos":[…],"sugerencias":[…],"revisarAMano":[…]}</c> (los de antes no traen <c>revisarAMano</c>).
    /// </summary>
    private sealed record InformeGuardado(List<FalloPreparacionDto?>? Fallos, List<string?>? Sugerencias, List<AvisoAManoDto?>? RevisarAMano);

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
