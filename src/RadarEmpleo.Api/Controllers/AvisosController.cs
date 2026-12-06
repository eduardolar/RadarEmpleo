using Microsoft.AspNetCore.Mvc;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Services.Avisos;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Api.Controllers;

/// <summary>
/// «Avisos en este móvil» (F12): el móvil se suscribe al resumen diario o se da de baja. Solo desde un móvil vinculado, con
/// su token; en la demo, nada.
/// </summary>
[ApiController]
[Route("api/movil/avisos")]
[Produces("application/json")]
[NoEnDemo]
[SoloMovil]
public class AvisosController(AvisosService avisos, IEmisorAvisos emisor) : ControllerBase
{
    /// <summary>La clave pública VAPID del PC, para suscribirse. 409 si los avisos no funcionan en este PC.</summary>
    [HttpGet("clave")]
    [ProducesResponseType<ClaveAvisosDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public ClaveAvisosDto Clave() => new(emisor.ClavePublica());

    /// <summary>Activa los avisos en este móvil con la suscripción de su navegador (la de antes, si la había, deja de valer).</summary>
    [HttpPost]
    [RequestSizeLimit(SuscribirAvisosRequest.TamanoMaximo)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Suscribir(SuscribirAvisosRequest peticion)
    {
        await avisos.SuscribirAsync(Movil, peticion, HttpContext.RequestAborted);
        return NoContent();
    }

    /// <summary>Apaga los avisos en este móvil (si no estaban activados, no hace nada).</summary>
    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Quitar()
    {
        await avisos.QuitarAsync(Movil, HttpContext.RequestAborted);
        return NoContent();
    }

    private int Movil => SoloMovilAttribute.DispositivoDe(HttpContext)!.Value;
}
