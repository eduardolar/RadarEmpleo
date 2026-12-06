using Microsoft.AspNetCore.Mvc;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Domain;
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
    /// <summary>La dirección del PC en Tailscale, o null sin <c>Movil:DireccionRemota</c> (Ajustes explica cómo ponerla).</summary>
    [HttpGet("configuracion")]
    [SoloPc]
    public ConfiguracionMovilDto Configuracion() => dispositivos.Configuracion();

    /// <summary>Un código de un solo uso para el QR, que caduca a los 10 minutos (el anterior deja de valer).</summary>
    [HttpPost("vinculos")]
    [SoloPc]
    [ProducesResponseType<VinculoMovilDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public VinculoMovilDto Vincular(VincularMovilRequest peticion) => dispositivos.CrearVinculo(peticion.Nombre);

    /// <summary>
    /// El móvil canjea el código del QR por su token, que solo se da esta vez. Solo desde la propia app y con JSON: otra web
    /// abierta en el navegador da 403 y otro tipo de contenido 415, sin gastar intentos. Tras
    /// <see cref="LimiteCanjear.PorMinuto"/> códigos que no valen en un minuto, entre todos los móviles, 429. Con
    /// <c>Cache-Control: no-store</c>: la respuesta lleva el token y no se puede guardar en ninguna caché. Si el móvil ya
    /// estaba vinculado, manda su token de antes en <see cref="TokenMovilMiddleware.Cabecera"/> (lo pone el interceptor del
    /// front) y ese vínculo se da de baja en el mismo canje.
    /// </summary>
    [HttpPost("canjear")]
    [SoloDesdeLaApp]
    [ResponseCache(NoStore = true)]
    [RequestSizeLimit(CanjearCodigoMovilRequest.TamanoMaximo)]
    [ProducesResponseType<MovilVinculadoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public Task<MovilVinculadoDto> Canjear(CanjearCodigoMovilRequest peticion) =>
        dispositivos.CanjearAsync(peticion.Codigo, Request.Headers[TokenMovilMiddleware.Cabecera] is { Count: 1 } token ? token[0] : null);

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
