using Microsoft.AspNetCore.Mvc;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Api.Controllers;

/// <summary>Candidaturas: listado, ficha, alta, edición, borrado, cambio de estado, notas y documentos.</summary>
[ApiController]
[Route("api/candidaturas")]
[Produces("application/json")]
public class CandidaturasController(CandidaturasService candidaturas, DocumentosService documentos, RecordatoriosService recordatorios,
    IClasificadorCanal canal, DisponibilidadAgentes disponibilidad) : ControllerBase
{
    /// <summary>Lista las candidaturas (más recientes primero) con filtros opcionales.</summary>
    /// <param name="estado">Solo las de este estado.</param>
    /// <param name="texto">Busca en puesto, empresa, ubicación, portal y pega (sin distinguir tildes).</param>
    /// <param name="desde">Solo las detectadas desde este momento. Una fecha sola (2026-10-27) es desde la medianoche de Madrid.</param>
    [HttpGet]
    public Task<List<CandidaturaResumenDto>> Listar(
        [FromQuery] EstadoCandidatura? estado, [FromQuery] string? texto, [FromQuery] DateTime? desde) =>
        candidaturas.ListarAsync(new FiltroCandidaturas(estado, texto, desde));

    /// <summary>Ficha completa con historial, notas y recordatorios (desde el móvil, los documentos sin ruta ni carpeta).</summary>
    [HttpGet("{id:int}", Name = "ObtenerCandidatura")]
    [ProducesResponseType<CandidaturaDetalleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CandidaturaDetalleDto>> Obtener(int id) =>
        await candidaturas.ObtenerAsync(id) is { } detalle ? ParaQuienPregunta(detalle) : NotFound();

    /// <summary>
    /// Da de alta una candidatura en «Detectada» (crea o reutiliza la empresa por nombre). El origen lo pone el
    /// servidor: Manual desde el PC y Movil desde el móvil (un «origen» en el cuerpo se ignora).
    /// </summary>
    [HttpPost]
    [ProducesResponseType<CandidaturaDetalleDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<CandidaturaDetalleDto>> Crear(GuardarCandidaturaRequest datos)
    {
        var detalle = ParaQuienPregunta(await candidaturas.CrearAsync(datos, canal.Origen(HttpContext)));
        return CreatedAtRoute("ObtenerCandidatura", new { id = detalle.Id }, detalle);
    }

    /// <summary>El 400 de editar sin <c>fechaUltimoCambioLeida</c>: sin ella no se sabe si se pisa lo de otro.</summary>
    public const string MensajeFaltaVersion =
        "Falta la versión de la ficha que tenías abierta. Recarga la página y vuelve a guardar.";

    /// <summary>
    /// Edita los datos de la candidatura (el estado se cambia con <c>POST {id}/estado</c>). Exige
    /// <c>fechaUltimoCambioLeida</c> (400 si falta): sin ella, un guardado pisaría un análisis de Claude o lo de otra
    /// pestaña. 409 si la candidatura ha cambiado desde esa versión.
    /// </summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType<CandidaturaDetalleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CandidaturaDetalleDto>> Editar(int id, GuardarCandidaturaRequest datos)
    {
        if (datos.FechaUltimoCambioLeida is null) throw new ValidacionException(MensajeFaltaVersion, "fechaUltimoCambioLeida");
        return await candidaturas.EditarAsync(id, datos) is { } detalle ? ParaQuienPregunta(detalle) : NotFound();
    }

    /// <summary>
    /// Guarda el texto de la oferta pegado en la ficha, para cuando la app no puede leerla (LinkedIn con sesión, una web
    /// que no responde): el análisis de encaje y la redacción lo usan en vez de descargarla. Vacío, lo borra. Se guarda
    /// normalizado; si así pasa de 20 000 caracteres, da 400 y no se guarda. El cuerpo no puede pasar de 1 MB (413). Como al editar, exige <c>fechaUltimoCambioLeida</c> (400 si falta) y da
    /// 409 si la candidatura ha cambiado desde esa versión.
    /// </summary>
    [HttpPut("{id:int}/texto-oferta")]
    [Consumes("application/json")]
    [RequestSizeLimit(1_048_576)]
    [ProducesResponseType<CandidaturaDetalleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<CandidaturaDetalleDto>> GuardarTextoOferta(int id, GuardarTextoOfertaRequest peticion)
    {
        if (peticion.FechaUltimoCambioLeida is null) throw new ValidacionException(MensajeFaltaVersion, "fechaUltimoCambioLeida");
        return await candidaturas.GuardarTextoOfertaAsync(id, peticion) is { } detalle ? ParaQuienPregunta(detalle) : NotFound();
    }

    /// <summary>Borra la candidatura con su historial, notas y recordatorios.</summary>
    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Borrar(int id) =>
        await candidaturas.BorrarAsync(id) ? NoContent() : NotFound();

    /// <summary>
    /// Cambia el estado. Devuelve 400 si falta el estado o no existe, y 409 si la transición no está
    /// permitida o si se descarta sin motivo. Al pasar a «Enviada» se rellena la fecha de envío y se
    /// programa un seguimiento a las 09:00 (Madrid) a +7 días; al pasar a «Entrevista» u «Oferta», descartar,
    /// cerrar o reabrir, los seguimientos pendientes se dan por hechos (y no se programa ninguno nuevo).
    /// </summary>
    [HttpPost("{id:int}/estado")]
    [ProducesResponseType<CandidaturaDetalleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CandidaturaDetalleDto>> CambiarEstado(int id, CambiarEstadoRequest peticion) =>
        await candidaturas.CambiarEstadoAsync(id, peticion, canal.Origen(HttpContext)) is { } detalle ? ParaQuienPregunta(detalle) : NotFound();

    /// <summary>
    /// Deshace el cambio de estado <c>cambioId</c> (el apunte del historial que creó el movimiento) si sigue
    /// siendo el último y tiene menos de 10 minutos: vuelve al estado anterior (aunque el flujo normal no
    /// deje retroceder), restaura las fechas y el motivo, y borra el apunte del historial y el seguimiento
    /// que programó (o reabre el que cerró). Devuelve 400 sin <c>cambioId</c>, 404 si la candidatura no
    /// existe y 409 si ese cambio ya no es el último, si solo tiene el alta, si ya ha pasado el tiempo o si
    /// otra petición la ha cambiado entre medias.
    /// </summary>
    [HttpPost("{id:int}/estado/deshacer")]
    [Consumes("application/json")]
    [ProducesResponseType<CandidaturaDetalleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<CandidaturaDetalleDto>> DeshacerCambioEstado(int id, DeshacerCambioEstadoRequest peticion) =>
        await candidaturas.DeshacerCambioEstadoAsync(id, peticion) is { } detalle ? ParaQuienPregunta(detalle) : NotFound();

    /// <summary>Añade una nota con la fecha de ahora. El origen lo pone el servidor, como en el alta.</summary>
    [HttpPost("{id:int}/notas")]
    [ProducesResponseType<NotaDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<NotaDto>> AnadirNota(int id, CrearNotaRequest peticion)
    {
        var nota = await candidaturas.AnadirNotaAsync(id, peticion, canal.Origen(HttpContext));
        if (nota is null) return NotFound();
        return CreatedAtRoute("ObtenerCandidatura", new { id }, nota);
    }

    /// <summary>
    /// Apunta un recordatorio de esta candidatura (una entrevista, un plazo…). El día y la hora son de Madrid;
    /// sin hora, las 09:00. Devuelve 400 si faltan datos, 404 si la candidatura no existe, 409 si está
    /// descartada o cerrada y 415 si el cuerpo no es JSON.
    /// </summary>
    [HttpPost("{id:int}/recordatorios")]
    [Consumes("application/json")]
    [ProducesResponseType<RecordatorioDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<RecordatorioDto>> AnadirRecordatorio(int id, GuardarRecordatorioRequest peticion)
    {
        var recordatorio = await recordatorios.CrearAsync(peticion, id);
        if (recordatorio is null) return NotFound();
        return CreatedAtRoute(RecordatoriosController.RutaObtener, new { id = recordatorio.Id }, recordatorio);
    }

    /// <summary>
    /// Vincula a la ficha un archivo de Curriculum (normalmente uno de <c>GET /api/documentos/sugeridos</c>)
    /// y lo deja como el vigente de su tipo. Devuelve 400 si la ruta no es válida, 404 si la candidatura no
    /// existe y 409 si no está el archivo, ya está vinculado o falta la carpeta Curriculum. En la demo y desde el móvil, 403.
    /// </summary>
    [HttpPost("{id:int}/documentos")]
    [NoEnDemo]
    [SoloPcSalvoDemo]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DocumentoDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DocumentoDto>> VincularDocumento(int id, VincularDocumentoRequest peticion)
    {
        var documento = await documentos.VincularAsync(id, peticion);
        if (documento is null) return NotFound();
        return CreatedAtRoute("ObtenerCandidatura", new { id }, documento);
    }

    /// <summary>
    /// Desde el móvil en modo Local, los documentos de la ficha van solo con su nombre, sin la ruta ni la carpeta (D7 de la
    /// F12). Desde el PC y en la demo, completos.
    /// </summary>
    private CandidaturaDetalleDto ParaQuienPregunta(CandidaturaDetalleDto detalle) =>
        disponibilidad.SoloNombreDeDocumentos(HttpContext) ? detalle.ConDocumentosSoloPorNombre() : detalle;
}
