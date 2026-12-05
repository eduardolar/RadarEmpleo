using Microsoft.AspNetCore.Mvc;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Movil;

namespace RadarEmpleo.Api.Controllers;

/// <summary>
/// Vincular y desvincular móviles (F12). Vincular, ver la lista y desvincular, solo desde el PC; canjear el código del QR,
/// desde el móvil y sin token (es la única ruta de <c>/api</c> que lo deja, <see cref="TokenMovilMiddleware"/>). En la demo,
/// nada.
/// </summary>
[ApiController]
[Route("api/movil")]
[Produces("application/json")]
[NoEnDemo]
public class MovilController(DispositivosMovilService dispositivos) : ControllerBase
{
    /// <summary>Un código de un solo uso para el QR, que caduca a los 10 minutos (el anterior deja de valer).</summary>
    [HttpPost("vinculos")]
    [SoloPc]
    [ProducesResponseType<VinculoMovilDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public VinculoMovilDto Vincular(VincularMovilRequest peticion) => dispositivos.CrearVinculo(peticion.Nombre);

    /// <summary>El móvil canjea el código del QR por su token, que solo se da esta vez.</summary>
    [HttpPost("canjear")]
    [RequestSizeLimit(CanjearCodigoMovilRequest.TamanoMaximo)]
    [ProducesResponseType<MovilVinculadoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<MovilVinculadoDto> Canjear(CanjearCodigoMovilRequest peticion) => dispositivos.CanjearAsync(peticion.Codigo);

    /// <summary>Los móviles vinculados.</summary>
    [HttpGet("dispositivos")]
    [SoloPc]
    public Task<List<DispositivoMovilDto>> Listar() => dispositivos.ListarAsync();

    /// <summary>«Desvincular» (y, antes de volver a vincular, «Cambiar el código»): el token deja de valer al momento.</summary>
    [HttpDelete("dispositivos/{id:int}")]
    [SoloPc]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Desvincular(int id) => await dispositivos.DesvincularAsync(id) ? NoContent() : NotFound();

    /// <summary>«Desvincular este móvil», desde el propio móvil y con su token. Sin móvil en la petición (el PC), 404.</summary>
    [HttpDelete("yo")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DesvincularEste() =>
        HttpContext.Items[TokenMovilMiddleware.ClaveDispositivo] is int id && await dispositivos.DesvincularAsync(id) ? NoContent() : NotFound();
}
