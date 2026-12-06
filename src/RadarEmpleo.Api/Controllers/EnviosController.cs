using Microsoft.AspNetCore.Mvc;
using RadarEmpleo.Api.Errores;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Api.Controllers;

/// <summary>
/// Enviar una candidatura por correo (F9, apartado 2.6 del plan): crear el borrador con la vista previa, verlo, cambiarlo,
/// descartarlo, enviarlo («Enviar correo») y, si no se sabe si salió, decir «Sí, salió» o «No salió». Verlos se puede desde
/// cualquier sitio (desde el móvil, con los <c>puede…</c> a false); lo que cambia algo, solo desde el PC (<c>[SoloPc]</c>:
/// 403 antes de leer el cuerpo) y, crear y enviar, además con el correo configurado (<c>[CorreoActivado]</c>: 409
/// <c>CorreoSinConfigurar</c>). Los cuerpos solo se admiten como JSON (415 con un formulario o <c>text/plain</c>); sin
/// <c>[Consumes]</c> a propósito, como en <see cref="AgentesController"/>: daría el 415 antes que el 403. Los 409 llevan su
/// <c>codigo</c> (<see cref="CodigosEnvio"/> y <see cref="CodigosCorreo"/>) y el de un envío que ya ocupa la candidatura,
/// además, <c>envioActivoId</c>. El cliente nunca manda rutas ni la cuenta «De», y las respuestas no llevan rutas ni el
/// token. Los POST y el PUT no se cortan si el navegador se va: un envío empezado siempre acaba guardado.
/// </summary>
[ApiController]
[Route("api")]
[Produces("application/json")]
public class EnviosController(EnviosService envios, DisponibilidadAgentes disponibilidad) : ControllerBase
{
    public const string RutaObtener = "ObtenerEnvio";

    /// <summary>El <c>detail</c> del 404 de un envío que no existe.</summary>
    public const string MensajeNoEncontrado = "Ya no se encuentra esta solicitud.";

    /// <summary>El <c>detail</c> del 404 de una candidatura que no existe.</summary>
    public const string MensajeCandidaturaNoEncontrada = PreparacionesController.MensajeCandidaturaNoEncontrada;

    /// <summary>
    /// Crea el borrador del correo (EsperaTuOk) con los PDF de la última preparación Lista, el destino propuesto y la
    /// plantilla; por un portal, la solicitud que envía Eduardo (LoTerminasTu): 201 con él y su <c>Location</c>. 400 sin
    /// canal o con un enlace que no vale (campo <c>enlace</c>); 404 si la candidatura no existe; 409 <c>CorreoSinConfigurar</c>
    /// (solo por correo: un portal no lo necesita), <c>OfertaCerrada</c> (por un portal, sin <c>usarIgualmente</c>),
    /// <c>EnvioActivo</c> (con <c>envioActivoId</c>), <c>YaEnviada</c>, <c>CandidaturaNoPreparada</c>,
    /// <c>SinPreparacionLista</c>, <c>PreparacionActiva</c>, <c>SinAdjuntos</c>, <c>AdjuntoCambiado</c> o
    /// <c>AdjuntosDemasiadoGrandes</c>.
    /// </summary>
    [HttpPost("candidaturas/{candidaturaId:int}/envios")]
    [SoloPc]
    [RequestSizeLimit(CrearEnvioRequest.TamanoMaximo)]
    [ProducesResponseType<EnvioDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<EnvioDto>> Crear(int candidaturaId, CrearEnvioRequest peticion, [FromServices] OpcionesCorreo opciones)
    {
        // El correo hace falta solo para el correo: un portal no lo usa (por eso aquí no va [CorreoActivado]).
        if (peticion.Canal == CanalEnvio.Correo && !opciones.Configurado)
            throw new ReglaNegocioException(ConexionCorreo.MensajeSinConfigurar, CodigosCorreo.SinConfigurar);
        return await envios.CrearAsync(candidaturaId, peticion) is { } envio
            ? CreatedAtRoute(RutaObtener, new { id = envio.Id }, envio)
            : CandidaturaNoEncontrada();
    }

    /// <summary>
    /// Los canales que se ofrecen para enviarla (el previsto, el sugerido por el enlace y los que admite crear). 404 si la
    /// candidatura no existe.
    /// </summary>
    [HttpGet("candidaturas/{candidaturaId:int}/envios/canales")]
    [ProducesResponseType<CanalesEnvioDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CanalesEnvioDto>> Canales(int candidaturaId, CancellationToken cancelacion) =>
        await envios.CanalesAsync(candidaturaId, cancelacion) is { } canales ? canales : CandidaturaNoEncontrada();

    /// <summary>Los de la candidatura, del más nuevo al más viejo. 404 si la candidatura no existe.</summary>
    [HttpGet("candidaturas/{candidaturaId:int}/envios")]
    [ProducesResponseType<List<EnvioDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<List<EnvioDto>>> Listar(int candidaturaId, CancellationToken cancelacion) =>
        await envios.ListarAsync(candidaturaId, cancelacion) is { } lista ? lista.Select(ParaQuienPregunta).ToList() : CandidaturaNoEncontrada();

    /// <summary>
    /// Los envíos de todas las candidaturas, del último en cambiar de estado al primero, solo con de quién son, el canal, el
    /// estado y desde cuándo (sin el correo ni los adjuntos). Se puede ver desde cualquier sitio, también el móvil.
    /// </summary>
    /// <param name="desde">Solo los que han entrado en su estado desde este momento. Una fecha sola (2026-12-01) es desde la
    /// medianoche de Madrid.</param>
    /// <param name="estado">Solo los que están en este estado.</param>
    /// <param name="cancelacion">Se corta si el navegador se va (solo lee).</param>
    [HttpGet("envios")]
    [ProducesResponseType<List<EnvioResumenDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<List<EnvioResumenDto>> ListarTodos([FromQuery] DateTime? desde, [FromQuery] EstadoEnvio? estado,
        CancellationToken cancelacion) =>
        envios.ListarTodosAsync(desde, estado, cancelacion);

    /// <summary>Un envío.</summary>
    [HttpGet("envios/{id:int}", Name = RutaObtener)]
    [ProducesResponseType<EnvioDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<EnvioDto>> Obtener(int id, CancellationToken cancelacion) =>
        await envios.ObtenerAsync(id, cancelacion) is { } envio ? ParaQuienPregunta(envio) : NoEncontrado();

    /// <summary>
    /// Cambia el borrador (para, asunto, cuerpo y si va la carta) sobre el que se estaba viendo: 200 con él y su
    /// <c>hashResumen</c> nuevo, y la cuenta conectada ahora en «De». 400 por campo (<c>para</c>, <c>asunto</c>,
    /// <c>cuerpo</c>, <c>adjuntosIds</c>, <c>hashResumen</c>); 409 <c>ResumenCambiado</c>, <c>EnvioNoEditable</c>,
    /// <c>SinPreparacionLista</c> o los de los adjuntos.
    /// </summary>
    [HttpPut("envios/{id:int}/correo")]
    [SoloPc]
    [RequestSizeLimit(EditarCorreoEnvioRequest.TamanoMaximo)]
    [ProducesResponseType<EnvioDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<EnvioDto>> Editar(int id, EditarCorreoEnvioRequest peticion) =>
        await envios.EditarAsync(id, peticion) is { } envio ? envio : NoEncontrado();

    /// <summary>
    /// «Enviar correo»: lo manda tal como se vio (<c>hashResumen</c>) y contesta cuando Outlook dice cómo ha ido: 200 con
    /// el envío en Enviada, en SinConfirmar (no se sabe si salió) o otra vez en EsperaTuOk con su <c>error</c> (seguro que no
    /// salió). Repetirlo con el mismo resumen (doble clic) da 200 con cómo está, sin mandar otro. 400 sin destino (campo
    /// <c>para</c>) o sin resumen; 409 <c>ResumenCambiado</c>, <c>AdjuntoCambiado</c>, <c>EnvioNoConfirmable</c>,
    /// <c>SinPreparacionLista</c>, <c>CandidaturaNoPreparada</c> (la candidatura ya no está en Preparada),
    /// <c>CorreoNoConectado</c>, <c>DestinoNoPermitido</c> o <c>CuentaCambiada</c>, y en todos sigue como estaba.
    /// </summary>
    [HttpPost("envios/{id:int}/confirmar")]
    [SoloPc]
    [CorreoActivado]
    [RequestSizeLimit(ConfirmarEnvioRequest.TamanoMaximo)]
    [ProducesResponseType<EnvioDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<EnvioDto>> Confirmar(int id, ConfirmarEnvioRequest peticion) =>
        await envios.ConfirmarAsync(id, peticion.HashResumen) is { } envio ? envio : NoEncontrado();

    /// <summary>
    /// «Sí, salió» de uno sin confirmar: 200 con él en Enviada (y la candidatura en Enviada con su seguimiento y la nota).
    /// 409 <c>EnvioNoConfirmable</c> si no está sin confirmar.
    /// </summary>
    [HttpPost("envios/{id:int}/ya-enviada")]
    [SoloPc]
    [RequestSizeLimit(PeticionVacia.TamanoMaximo)]
    [ProducesResponseType<EnvioDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<EnvioDto>> YaEnviada(int id, PeticionVacia cuerpo) =>
        await envios.YaEnviadaAsync(id) is { } envio ? envio : NoEncontrado();

    /// <summary>
    /// «No salió» de uno sin confirmar: 200 con él en Fallido (deja preparar otro). 409 <c>EnvioNoConfirmable</c> si no
    /// está sin confirmar. Va aparte de <see cref="Cancelar"/> para que un «Descartar borrador» con datos viejos nunca dé
    /// por no salido un correo que pudo salir.
    /// </summary>
    [HttpPost("envios/{id:int}/no-salio")]
    [SoloPc]
    [RequestSizeLimit(PeticionVacia.TamanoMaximo)]
    [ProducesResponseType<EnvioDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<EnvioDto>> NoSalio(int id, PeticionVacia cuerpo) =>
        await envios.NoSalioAsync(id) is { } envio ? envio : NoEncontrado();

    /// <summary>
    /// «Descartar borrador»: solo de uno en EsperaTuOk, que pasa a Cancelada: 200 con él. 409 <c>EnvioNoEditable</c> en
    /// cualquier otro estado, también sin confirmar, sin tocar nada.
    /// </summary>
    [HttpPost("envios/{id:int}/cancelar")]
    [SoloPc]
    [RequestSizeLimit(PeticionVacia.TamanoMaximo)]
    [ProducesResponseType<EnvioDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<EnvioDto>> Cancelar(int id, PeticionVacia cuerpo) =>
        await envios.CancelarAsync(id) is { } envio ? envio : NoEncontrado();

    /// <summary>
    /// «Ya la he enviado» de una solicitud por portal: 200 con ella en Enviada (y la candidatura en Enviada con su seguimiento
    /// y la nota). Repetirlo con el mismo resumen (doble clic) da 200 sin tocar nada. 400 sin resumen o con un texto que no
    /// vale (campo <c>textoConfirmacion</c>); 409 <c>EnvioNoConfirmable</c> o <c>ResumenCambiado</c>, y en los dos sigue como
    /// estaba. Un PDF cambiado desde la revisión no lo impide: lo dice la nota (D61).
    /// </summary>
    [HttpPost("envios/{id:int}/ya-la-he-enviado")]
    [SoloPc]
    [RequestSizeLimit(YaLaHeEnviadoRequest.TamanoMaximo)]
    [ProducesResponseType<EnvioDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<EnvioDto>> YaLaHeEnviado(int id, YaLaHeEnviadoRequest peticion) =>
        await envios.YaLaHeEnviadoAsync(id, peticion) is { } envio ? envio : NoEncontrado();

    /// <summary>
    /// La hoja de una solicitud por portal: el enlace, los PDF, la carta como texto, las respuestas habituales y los avisos.
    /// Se puede ver desde cualquier sitio (también el móvil, con <c>puedeDecirQueLaEnviaste</c> a false y, en modo Local, sin
    /// <c>textoCarta</c>: de los documentos solo el nombre). 409 <c>EnvioNoEsPortal</c> si el envío es por correo.
    /// </summary>
    [HttpGet("envios/{id:int}/hoja")]
    [ProducesResponseType<HojaSolicitudDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<HojaSolicitudDto>> Hoja(int id, CancellationToken cancelacion) =>
        await envios.HojaAsync(id, cancelacion) is { } hoja
            ? disponibilidad.MotivoSoloPc(HttpContext) is null ? hoja
                : hoja.SoloLectura(sinContenido: disponibilidad.SoloNombreDeDocumentos(HttpContext))
            : NoEncontrado();

    /// <summary>
    /// «Responder las preguntas con Claude» (F10b): encola una ResponderFormulario con las preguntas pegadas en la hoja de una
    /// solicitud por portal pendiente: 202 con la ejecución y su <c>Location</c> (se sigue con
    /// <c>GET /api/agentes/ejecuciones/{id}</c> y el resultado sale en <see cref="RespuestasFormulario"/>). Solo desde el PC y
    /// con los agentes encendidos (403 antes de leer el cuerpo). 400 en el campo <c>preguntas</c>; 404 si no existe; 409
    /// <c>EnvioNoEsPortal</c>, <c>EnvioNoConfirmable</c> (ya no está pendiente), <c>PreguntasEnMarcha</c> (con su
    /// <c>ejecucionId</c>), sin carpeta Curriculum o con el tope de hoy. Las preguntas van al prompt como datos.
    /// </summary>
    [HttpPost("envios/{id:int}/preguntas")]
    [SoloPcConAgentes]
    [RequestSizeLimit(PreguntasFormularioRequest.TamanoMaximo)]
    [ProducesResponseType<EjecucionAgenteDto>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<EjecucionAgenteDto>> Preguntas(int id, PreguntasFormularioRequest peticion,
        [FromServices] AgentesService agentes) =>
        await agentes.EncolarResponderFormularioAsync(id, peticion.Preguntas) is { } ejecucion
            ? AcceptedAtRoute(AgentesController.RutaObtener, new { id = ejecucion.Id }, ejecucion)
            : NoEncontrado();

    /// <summary>
    /// Las respuestas de la última ResponderFormulario de esta solicitud que terminó bien, para verlas y copiarlas desde
    /// cualquier sitio (también el móvil, como la hoja): solo lee lo ya guardado, no lanza ni gasta nada, y no enseña las
    /// ejecuciones de los agentes. 204 si no hay ninguna con respuestas; 404 si la solicitud no existe.
    /// </summary>
    [HttpGet("envios/{id:int}/preguntas/ultima")]
    [ProducesResponseType<RespuestasFormularioDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RespuestasFormularioDto>> UltimasRespuestasFormulario(int id, [FromServices] AgentesService agentes,
        CancellationToken cancelacion) =>
        await agentes.UltimasRespuestasFormularioAsync(id, cancelacion) switch
        {
            (false, _) => NoEncontrado(),
            (true, { } ultimas) => ultimas,
            _ => NoContent()
        };

    /// <summary>
    /// Las respuestas que ha dejado una ResponderFormulario de esta solicitud: una por pregunta, con su estado (Propuesta,
    /// Revisala o NecesitaTuRespuesta); vacías mientras no ha terminado bien. 404 si no existe o es de otra solicitud.
    /// </summary>
    [HttpGet("envios/{id:int}/preguntas/{ejecucionId:int}")]
    [SoloPcConAgentes]
    [ProducesResponseType<RespuestasFormularioDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RespuestasFormularioDto>> RespuestasFormulario(int id, int ejecucionId,
        [FromServices] AgentesService agentes, CancellationToken cancelacion) =>
        await agentes.RespuestasFormularioAsync(id, ejecucionId, cancelacion) is { } respuestas
            ? respuestas
            : RespuestasValidacion.NoEncontrado(AgentesController.MensajeEjecucionNoEncontrada);

    /// <summary>
    /// Desde donde no se puede cambiar nada (el móvil, la demo, otra web), sin acciones; desde el móvil en modo Local,
    /// además sin el texto del correo (de los documentos, solo el nombre).
    /// </summary>
    private EnvioDto ParaQuienPregunta(EnvioDto envio) =>
        disponibilidad.MotivoSoloPc(HttpContext) is null ? envio
            : envio.SoloLectura(sinContenido: disponibilidad.SoloNombreDeDocumentos(HttpContext));

    private static ActionResult NoEncontrado() => RespuestasValidacion.NoEncontrado(MensajeNoEncontrado);

    private static ActionResult CandidaturaNoEncontrada() => RespuestasValidacion.NoEncontrado(MensajeCandidaturaNoEncontrada);
}
