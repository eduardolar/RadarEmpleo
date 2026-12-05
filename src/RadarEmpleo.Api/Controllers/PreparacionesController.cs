using Microsoft.AspNetCore.Mvc;
using RadarEmpleo.Api.Errores;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Api.Controllers;

/// <summary>
/// Preparar el CV y la carta de una candidatura con Claude (F8): lo que propone el diálogo, pedirla, verla, cancelarla,
/// reintentarla y usarla igualmente. Como los demás endpoints de agentes, solo desde el PC y con los agentes encendidos (<c>[SoloPcConAgentes]</c>:
/// 403 si no, antes de leer el cuerpo); verlas (los GET con <c>[LecturaAgentes]</c>), también en la demo. Los 409 llevan su <c>codigo</c> (<see cref="CodigosPreparacion"/>) y el de una
/// preparación ya en marcha, además, <c>preparacionActivaId</c>. Lo que llega en la petición nunca va al prompt: la ruta
/// del CV tiene que ser una de las que ofrece la app y el stack, solo letras y números. Los POST no se cortan si el
/// navegador se va: así nunca queda una preparación creada sin su paso en la cola.
/// </summary>
[ApiController]
[Route("api")]
[Produces("application/json")]
[SoloPcConAgentes]
public class PreparacionesController(PreparacionesService preparaciones) : ControllerBase
{
    public const string RutaObtener = "ObtenerPreparacion";

    /// <summary>El <c>detail</c> del 404 de una preparación que no existe.</summary>
    public const string MensajeNoEncontrada = "Ya no se encuentra esta preparación del CV y la carta.";

    /// <summary>El error de <c>GET /api/preparaciones</c> sin <c>activas=true</c>.</summary>
    public const string MensajeSoloActivas = "Solo se pueden pedir las preparaciones que están en marcha (activas=true).";
    public const string CampoActivas = "activas";

    /// <summary>El <c>detail</c> del 404 de una candidatura que no existe.</summary>
    public const string MensajeCandidaturaNoEncontrada = "Ya no se encuentra esta candidatura.";

    /// <summary>
    /// Lo que propone la app para el diálogo: los CV de partida (el sugerido primero), el stack, si va con carta, cómo se
    /// llamarán los archivos y si se puede pedir ahora (si no, el motivo). 404 si la candidatura no existe.
    /// </summary>
    [HttpGet("candidaturas/{candidaturaId:int}/preparaciones/opciones")]
    [ProducesResponseType<OpcionesPreparacionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OpcionesPreparacionDto>> Opciones(int candidaturaId, CancellationToken cancelacion) =>
        await preparaciones.OpcionesAsync(candidaturaId, cancelacion) is { } opciones ? opciones : CandidaturaNoEncontrada();

    /// <summary>
    /// Pide la preparación: 202 con ella (en cola) y su <c>Location</c>. 400 si el stack no vale o el CV no es uno de los
    /// que ofrece la app, o se pide carta y ese CV no tiene la suya al lado; 404 si la candidatura no existe; 409 si no se puede ahora (ya hay una en marcha, no está en
    /// Detectada, la oferta está cerrada, falta el análisis del encaje, el tope de hoy…). El canal no va aquí.
    /// </summary>
    [HttpPost("candidaturas/{candidaturaId:int}/preparaciones")]
    [RequestSizeLimit(PrepararCandidaturaRequest.TamanoMaximo)]
    [ProducesResponseType<PreparacionDto>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<PreparacionDto>> Preparar(int candidaturaId, PrepararCandidaturaRequest peticion) =>
        await preparaciones.PrepararAsync(candidaturaId, peticion) is { } preparacion
            ? AcceptedAtRoute(RutaObtener, new { id = preparacion.Id }, preparacion)
            : CandidaturaNoEncontrada();

    /// <summary>Las de la candidatura, de la más nueva a la más vieja. 404 si la candidatura no existe.</summary>
    [HttpGet("candidaturas/{candidaturaId:int}/preparaciones")]
    [LecturaAgentes]
    [ProducesResponseType<List<PreparacionDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<List<PreparacionDto>>> Listar(int candidaturaId, CancellationToken cancelacion) =>
        await preparaciones.ListarAsync(candidaturaId, cancelacion) is { } lista ? lista : CandidaturaNoEncontrada();

    /// <summary>
    /// Las preparaciones activas de todas las candidaturas (en cola, redactando, revisando o corrigiendo), de la más nueva a
    /// la más vieja. Solo con <c>activas=true</c>: sin él o con false, 400 en <c>activas</c> (no se listan todas).
    /// </summary>
    [HttpGet("preparaciones")]
    [LecturaAgentes]
    [ProducesResponseType<List<PreparacionDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<List<PreparacionDto>> Activas([FromQuery] bool? activas, CancellationToken cancelacion) =>
        activas == true ? preparaciones.ListarActivasAsync(cancelacion) : throw new ValidacionException(MensajeSoloActivas, CampoActivas);

    /// <summary>Una preparación (el front la pide cada 5 s mientras está activa).</summary>
    [HttpGet("preparaciones/{id:int}", Name = RutaObtener)]
    [LecturaAgentes]
    [ProducesResponseType<PreparacionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PreparacionDto>> Obtener(int id, CancellationToken cancelacion) =>
        await preparaciones.ObtenerAsync(id, cancelacion) is { } preparacion ? preparacion : NoEncontrada();

    /// <summary>La deja Cancelada y corta el paso en marcha: 200 con ella. 409 si ya ha terminado.</summary>
    [HttpPost("preparaciones/{id:int}/cancelar")]
    [RequestSizeLimit(PeticionVacia.TamanoMaximo)]
    [ProducesResponseType<PreparacionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<PreparacionDto>> Cancelar(int id, PeticionVacia cuerpo) =>
        await preparaciones.CancelarAsync(id) is { } preparacion ? preparacion : NoEncontrada();

    /// <summary>
    /// En Error repite el paso que falló; en ConFallos pide una corrección más: 200 con ella (mismo id). 409 si no está en
    /// ninguno de los dos, si el paso no cabe en el tope de uso de la preparación (no se lo salta) o en el de hoy.
    /// </summary>
    [HttpPost("preparaciones/{id:int}/reintentar")]
    [RequestSizeLimit(PeticionVacia.TamanoMaximo)]
    [ProducesResponseType<PreparacionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<PreparacionDto>> Reintentar(int id, PeticionVacia cuerpo) =>
        await preparaciones.ReintentarAsync(id) is { } preparacion ? preparacion : NoEncontrada();

    /// <summary>
    /// «Usarla igualmente»: da por buena una preparación que ha quedado con fallos del revisor. Queda Lista, el CV y la carta
    /// se dejan en la carpeta de la semana y se vinculan a la ficha, y la candidatura pasa a Preparada si estaba en Detectada:
    /// 200 con ella. 409 si no está en ConFallos (<c>PreparacionNoUsableIgualmente</c>), si los fallos son de las reglas de
    /// la app (<c>FallosDeReglas</c>: no hay documentos válidos) o si no se pueden dejar los documentos.
    /// </summary>
    [HttpPost("preparaciones/{id:int}/usar-igualmente")]
    [RequestSizeLimit(PeticionVacia.TamanoMaximo)]
    [ProducesResponseType<PreparacionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<PreparacionDto>> UsarIgualmente(int id, PeticionVacia cuerpo) =>
        await preparaciones.UsarIgualmenteAsync(id) is { } preparacion ? preparacion : NoEncontrada();

    private static ActionResult NoEncontrada() => RespuestasValidacion.NoEncontrado(MensajeNoEncontrada);

    private static ActionResult CandidaturaNoEncontrada() => RespuestasValidacion.NoEncontrado(MensajeCandidaturaNoEncontrada);
}
