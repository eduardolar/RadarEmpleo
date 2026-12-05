using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Documentos;
using RadarEmpleo.Services.Ofertas;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Revisar (F8, D3): el paso de una <see cref="Preparacion"/> en Revisando. Claude, sin herramientas, revisa el CV y la
/// carta que dejó Redactar:
/// <list type="number">
/// <item>Al preparar: monta el prompt (<see cref="PromptRevisar"/>) con la ficha, la oferta, el análisis, el perfil, los
/// tramos del CV de partida (la referencia) y los del CV y la carta de la vuelta actual: la copia de partida de la
/// preparación con los cambios de <c>vuelta-n\propuesta.json</c>, como los escribió Redactar.</item>
/// <item>Al aplicar: comprueba la salida (<see cref="SalidaRevisar"/>; los fallos descartados se apuntan en el log de la
/// ejecución) y guarda el informe. Con Lista, la preparación queda Lista y se publica (<see cref="PublicadorPreparacion"/>);
/// si no se puede publicar, queda en Error con el veredicto Lista guardado (<see cref="Preparacion.FallarAlPublicar"/>) y la
/// ejecución termina bien: «Reintentar» solo vuelve a publicar, sin Claude.
/// Con Corregir, pasa a Corrigiendo y devuelve el paso siguiente (Redactar con los fallos) si quedan correcciones y todos
/// los fallos se pueden arreglar cambiando textos; si no, queda en ConFallos.</item>
/// </list>
/// En una revisión otra vez (<see cref="Preparacion.VolverARevisar"/>) revisa lo mismo, los documentos de la vuelta actual,
/// pero con fallos queda siempre en ConFallos (decide Eduardo) y, si venía de Lista y la aprueba, no publica nada: sus
/// documentos ya están en la semana y en la ficha tal cual.
/// Un resultado de un paso viejo no se aplica. Si al guardar salta <see cref="DbUpdateConcurrencyException"/>, la han
/// cancelado entre medias: no sigue (<see cref="OrquestadorPreparacion"/>). Es scoped, como <see cref="ManejadorRedactar"/>.
/// </summary>
public sealed class ManejadorRevisar(IDbContextFactory<AppDbContext> factory, IClock reloj, ILectorCurriculum lector,
    ComprobadorOfertaAbierta comprobador, PublicadorPreparacion publicador, OpcionesEjecutor opciones, ILogger<ManejadorRevisar> log)
    : IManejadorTarea
{
    public const string MensajeNoSigue = "La preparación ya no está en este paso: no se ha revisado nada.";
    public const string MensajeCambiada = "La preparación ha cambiado mientras se revisaba (se ha cancelado): no sigue.";
    public const string MensajeSinDocumentos = "Faltan los documentos que escribió esta vuelta: no se pueden revisar. Empieza otra preparación.";
    /// <summary>El error de una preparación aprobada cuyos documentos no se han podido publicar.</summary>
    public const string MensajeNoPublicada =
        "El revisor ha dado por buenos los documentos, pero no se han podido dejar en la carpeta de la semana. Siguen aprobados: " +
        "«Volver a copiarlos» no los revisa otra vez ni gasta nada.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private Estado? _estado;

    /// <summary>Lo que se leyó al preparar y hace falta al aplicar.</summary>
    private sealed record Estado(int PreparacionId, DatosRevisar Datos, string RutaLog);

    public DefinicionTarea Definicion { get; } = DefinicionesTareas.Revisar.ConModelo(opciones.ModeloRevisar);

    /// <summary>Revisar solo se lanza como paso de una preparación (<see cref="ColaEjecuciones.EncolarAsync(int, int, CancellationToken)"/>).</summary>
    public Task<bool> ValidarAsync(int? candidaturaId, CancellationToken cancelacion) =>
        throw new ReglaNegocioException(ColaEjecuciones.MensajeSoloConPreparacion);

    public async Task<PreparacionTarea> ConstruirAsync(EjecucionAgente ejecucion, ContextoTarea contexto, CancellationToken cancelacion)
    {
        Preparacion? preparacion;
        await using (var db = await factory.CreateDbContextAsync(cancelacion))
        {
            preparacion = await db.Preparaciones.AsNoTracking().Include(p => p.Candidatura).ThenInclude(c => c.Empresa)
                .FirstOrDefaultAsync(p => p.Id == ejecucion.PreparacionId, cancelacion);
        }
        if (preparacion is null || !EnSuPaso(preparacion, ejecucion)) return PreparacionTarea.Terminada(new ResultadoTarea(MensajeNoSigue, null));

        var carpeta = new CarpetaPreparacion(opciones.CarpetaPreparaciones, preparacion.Id);
        var propuesta = carpeta.LeerPropuesta(preparacion.Vuelta) ?? throw Falta(carpeta);
        var cv = Partida(carpeta, TipoDocumento.CV);
        var carta = preparacion.ConCarta ? Partida(carpeta, TipoDocumento.Carta) : null;

        var candidatura = preparacion.Candidatura;
        var (comprobacion, pagina, pegada) = await comprobador.ComprobarAsync(candidatura.Enlace, candidatura.TextoOferta, cancelacion);
        var oferta = comprobacion.TextoDeLaOferta && !string.IsNullOrWhiteSpace(pagina.Texto) ? pagina.Texto : null;
        var perfil = await lector.LeerPerfilAsync(cancelacion);
        var datos = new DatosRevisar(candidatura.Empresa.Nombre, candidatura.Puesto, candidatura.Enlace, candidatura.Ubicacion,
            ManejadorAnalizarEncaje.TextoModalidad(candidatura), oferta, ManejadorRedactar.TextoEncaje(candidatura.Encaje), candidatura.Pega,
            candidatura.Analisis, perfil.Texto,
            [.. cv.Select(TramoRedactar.De)], ManejadorRedactar.ConCambios(cv, propuesta.Cv),
            carta?.Select(TramoRedactar.De).ToList(), carta is null ? null : ManejadorRedactar.ConCambios(carta, ConFecha(propuesta)),
            Frases(preparacion.CambiosJson), pagina.Recortada, pegada);
        var prompt = PromptRevisar.Montar(datos);
        _estado = new Estado(preparacion.Id, datos, contexto.RutaLog);

        var argumentos = ConstructorArgumentos.Construir(Definicion, Prompts.Esquema(Definicion), new ValoresArgumentos(contexto.CarpetaDatos));
        return PreparacionTarea.ConClaude(contexto.Peticion(Definicion, argumentos, prompt));
    }

    public async Task<ResultadoTarea> AplicarAsync(EjecucionAgente ejecucion, RespuestaClaude respuesta, CancellationToken cancelacion)
    {
        var estado = _estado ?? throw new InvalidOperationException("Revisar se aplica sin haberse preparado.");
        var revision = SalidaRevisar.Validar(respuesta.SalidaEstructurada, estado.Datos);
        Apuntar(estado, revision.Avisos);
        var informe = new InformePreparacion(revision.Fallos, revision.Sugerencias) { RevisarAMano = revision.RevisarAMano }.Serializar();
        return revision.Veredicto == VeredictoRevision.Lista
            ? await AprobarAsync(ejecucion, estado, informe, revision.RevisarAMano.Count, cancelacion)
            : await AnotarFallosAsync(ejecucion, estado, revision.Fallos, informe, cancelacion);
    }

    /// <summary>
    /// Lista: la preparación queda Lista y sus documentos se publican, todo en el mismo guardado. Si no se pueden publicar,
    /// queda en Error con el veredicto guardado (<see cref="FallarAlPublicarAsync"/>). Con algo para revisar a mano
    /// (<see cref="InformePreparacion.RevisarAMano"/>) queda igual de Lista, «con avisos»: lo dice el informe. En una
    /// revisión otra vez de una que ya estaba Lista no se publica nada (<see cref="AprobarSinPublicarAsync"/>).
    /// </summary>
    private async Task<ResultadoTarea> AprobarAsync(EjecucionAgente ejecucion, Estado estado, string informe, int aMano, CancellationToken cancelacion)
    {
        var documentos = estado.Datos.Carta is null ? "el CV" : "el CV y la carta";
        var avisos = aMano switch
        {
            0 => "",
            1 => " Hay 1 cosa que revisar a mano antes de enviar.",
            _ => $" Hay {aMano} cosas que revisar a mano antes de enviar."
        };
        switch (await AprobarSinPublicarAsync(ejecucion, estado, informe, cancelacion))
        {
            case true: return new ResultadoTarea($"Revisión otra vez sin fallos: {documentos} siguen como estaban.{avisos}", null);
            case false: return new ResultadoTarea(MensajeCambiada, null);
        }

        (Preparacion Preparacion, Publicacion Publicacion)? hecho;
        try
        {
            hecho = await publicador.PublicarAsync(estado.PreparacionId, p =>
            {
                if (!EnSuPaso(p, ejecucion)) return false;
                p.Aprobar(reloj.AhoraUtc, informe);
                return true;
            }, cancelacion);
        }
        catch (ReglaNegocioException error)
        {
            return await FallarAlPublicarAsync(ejecucion, estado, informe, error, cancelacion);
        }
        if (hecho is not { Publicacion: var publicacion }) return new ResultadoTarea(MensajeCambiada, null);
        return new ResultadoTarea((publicacion.CandidaturaPreparada
            ? $"Revisión sin fallos: {documentos} en la carpeta de la semana y la candidatura pasa a Preparada."
            : $"Revisión sin fallos: {documentos} en la carpeta de la semana; la candidatura ya no estaba en Detectada y no cambia de estado.")
            + avisos,
            null);
    }

    /// <summary>
    /// Una revisión otra vez de una preparación que estaba Lista: la aprueba y la guarda sin publicar (son los mismos
    /// documentos, ya publicados). Null si no es ese caso (hay que publicar como siempre); false si ha cambiado entre medias.
    /// </summary>
    private async Task<bool?> AprobarSinPublicarAsync(EjecucionAgente ejecucion, Estado estado, string informe, CancellationToken cancelacion)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var preparacion = await db.Preparaciones.FirstOrDefaultAsync(p => p.Id == estado.PreparacionId, cancelacion);
        if (preparacion is null || !EnSuPaso(preparacion, ejecucion) || preparacion.EstadoAntesDeRevisar != EstadoPreparacion.Lista)
            return null;
        preparacion.Aprobar(reloj.AhoraUtc, informe);
        try
        {
            await db.SaveChangesAsync(cancelacion);
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        return true;
    }

    /// <summary>
    /// Aprobada, pero sus documentos no se han podido publicar: queda en Error con el veredicto Lista y el informe guardados
    /// (<see cref="Preparacion.FallarAlPublicar"/>), para que «Reintentar» solo publique. La ejecución termina bien: el
    /// trabajo de Claude está hecho y guardado.
    /// </summary>
    private async Task<ResultadoTarea> FallarAlPublicarAsync(EjecucionAgente ejecucion, Estado estado, string informe,
        ReglaNegocioException error, CancellationToken cancelacion)
    {
        log.LogWarning("Revisar, preparación {Id}: aprobada, pero no se publica ({Codigo}): {Motivo}", estado.PreparacionId, error.Codigo,
            error.Message);
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var preparacion = await db.Preparaciones.FirstOrDefaultAsync(p => p.Id == estado.PreparacionId, cancelacion);
        if (preparacion is null || !EnSuPaso(preparacion, ejecucion)) return new ResultadoTarea(MensajeCambiada, null);
        preparacion.FallarAlPublicar(reloj.AhoraUtc, informe, MensajeNoPublicada);
        try
        {
            await db.SaveChangesAsync(cancelacion);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ResultadoTarea(MensajeCambiada, null);
        }
        return new ResultadoTarea($"Revisión sin fallos, pero no se han podido dejar los documentos en la carpeta de la semana: {error.Message}", null);
    }

    /// <summary>Corregir: pasa a Corrigiendo (y dice qué paso sigue) o, sin correcciones o con un fallo que no se arregla cambiando textos, a ConFallos.</summary>
    private async Task<ResultadoTarea> AnotarFallosAsync(EjecucionAgente ejecucion, Estado estado, IReadOnlyList<FalloCandidatura> fallos,
        string informe, CancellationToken cancelacion)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var preparacion = await db.Preparaciones.FirstOrDefaultAsync(p => p.Id == estado.PreparacionId, cancelacion);
        if (preparacion is null || !EnSuPaso(preparacion, ejecucion)) return new ResultadoTarea(MensajeNoSigue, null);
        var corregibles = fallos.All(f => f.Corregible);
        var otraVez = preparacion.RevisandoOtraVez;
        var queda = preparacion.AnotarFallos(reloj.AhoraUtc, informe, corregibles);
        try
        {
            await db.SaveChangesAsync(cancelacion);
        }
        catch (DbUpdateConcurrencyException)
        {
            // «Cancelar» la ha guardado entre medias: ya está como debe y al cerrar solo se le suma el coste.
            return new ResultadoTarea(MensajeCambiada, null);
        }
        var cuantos = fallos.Count == 1 ? "1 fallo" : $"{fallos.Count} fallos";
        var resumen = otraVez ? $"La revisión otra vez encuentra {cuantos}: queda para que decidas."
            : queda == EstadoPreparacion.Corrigiendo
            ? $"El revisor encuentra {cuantos}: se corrige (vuelta {preparacion.Vuelta} de {preparacion.VueltasMaximas})."
            : corregibles ? $"El revisor encuentra {cuantos} y no quedan correcciones."
            : $"El revisor encuentra {cuantos}, y alguno no se puede corregir cambiando textos.";
        return new ResultadoTarea(resumen, null, preparacion.EsActiva ? new PasoPreparacion(preparacion.Id, preparacion.Paso) : null);
    }

    /// <summary>
    /// Los fallos descartados, en el log de la ejecución (sin citas ni nada del CV: solo el documento y el tramo) y en el de
    /// la app. Si el log de la ejecución no se puede abrir, basta con el de la app.
    /// </summary>
    private void Apuntar(Estado estado, IReadOnlyList<string> avisos)
    {
        if (avisos.Count == 0) return;
        foreach (var aviso in avisos) log.LogWarning("Revisar, preparación {Id}: {Aviso}", estado.PreparacionId, aviso);
        try
        {
            File.AppendAllLines(estado.RutaLog, avisos.Select(a => $"[{reloj.AhoraUtc:O}] {a}"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(error, "No se han podido apuntar los avisos de Revisar en el log de la ejecución.");
        }
    }

    /// <summary>Los cambios de la carta con la fecha que escribió Redactar (<see cref="PropuestaGuardada.FechaCarta"/>), no la de hoy.</summary>
    private static List<CambioTramo> ConFecha(PropuestaGuardada propuesta) =>
        propuesta.FechaCarta is { } fecha ? [.. propuesta.Carta, fecha] : [.. propuesta.Carta];

    /// <summary>Los tramos de la copia de partida que guardó Redactar.</summary>
    private IReadOnlyList<Tramo> Partida(CarpetaPreparacion carpeta, TipoDocumento tipo)
    {
        LecturaDocx lectura;
        try
        {
            using var docx = new FileStream(carpeta.Partida(tipo), FileMode.Open, FileAccess.Read, FileShare.Read);
            lectura = LectorDocx.Tramos(docx, log);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ValidacionException)
        {
            log.LogWarning("No se ha podido leer la copia de partida ({Documento}) de una preparación ({Fallo}).", tipo, DatosEnLog.Fallo(error));
            throw Falta(carpeta);
        }
        if (lectura.MotivoNoApto is not null || lectura.Tramos.Count == 0) throw new ReglaNegocioException(MensajeSinDocumentos);
        return lectura.Tramos;
    }

    /// <summary>
    /// Faltan los documentos de la vuelta: si no está ni la carpeta, la limpieza se la ha llevado entera
    /// (<see cref="CarpetaPreparacion.MensajeBorrada"/>); si está, falta algo dentro.
    /// </summary>
    private static ReglaNegocioException Falta(CarpetaPreparacion carpeta) =>
        new(carpeta.Existe ? MensajeSinDocumentos : CarpetaPreparacion.MensajeBorrada);

    /// <summary>La preparación sigue en el paso de esta ejecución (revisando).</summary>
    private static bool EnSuPaso(Preparacion preparacion, EjecucionAgente ejecucion) =>
        preparacion.Estado == EstadoPreparacion.Revisando && preparacion.Paso == ejecucion.Paso;

    /// <summary>Lo que el redactor dice que ha cambiado, o null si no hay o no se entiende.</summary>
    private static List<string>? Frases(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<List<string?>>(json, Json)?.OfType<string>().ToList();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
