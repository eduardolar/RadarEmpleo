using Microsoft.AspNetCore.Mvc;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Api.Controllers;

/// <summary>
/// La cuenta de Outlook.com con la que se envían las candidaturas (F9): su estado, conectarla con el código de
/// dispositivo, cancelar la conexión y quitarla. El estado se ve desde cualquier sitio (desde el móvil, sin el código ni
/// acciones); lo que cambia algo, solo desde el PC (<c>[SoloPc]</c>: 403 antes de leer el cuerpo) y solo admite
/// <c>{}</c> como JSON (415 con un formulario). Los 409 llevan su <c>codigo</c> (<see cref="CodigosCorreo"/>). Nunca
/// se devuelve el token.
/// </summary>
[ApiController]
[Route("api/correo")]
[Produces("application/json")]
public class CorreoController(IConexionCorreo conexion, OpcionesCorreo opciones, DisponibilidadAgentes disponibilidad) : ControllerBase
{
    /// <summary>Cómo está la conexión y qué se puede hacer desde aquí.</summary>
    [HttpGet("estado")]
    [ProducesResponseType<EstadoCorreoDto>(StatusCodes.Status200OK)]
    public EstadoCorreoDto Estado() => Dto(conexion.Estado());

    /// <summary>
    /// Empieza a conectar y devuelve, en cuanto Microsoft lo da, 202 con el código, la página donde escribirlo y cuándo
    /// caduca (Conectando). Si ya se estaba conectando, el mismo código; si ya está conectada o el intento ha acabado
    /// antes de dar el código (Error), 200 con ese estado. 409 <c>CorreoSinConfigurar</c> sin <c>Correo:ClientId</c>.
    /// </summary>
    /// <remarks>Si el navegador se va, deja de esperar el código, pero la conexión sigue (se ve en el estado).</remarks>
    [HttpPost("conectar")]
    [SoloPc]
    [CorreoActivado]
    [RequestSizeLimit(PeticionVacia.TamanoMaximo)]
    [ProducesResponseType<EstadoCorreoDto>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<EstadoCorreoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<EstadoCorreoDto>> Conectar(PeticionVacia cuerpo, CancellationToken cancelacion)
    {
        var estado = Dto(await conexion.EmpezarAsync(cancelacion));
        return estado.Estado == EstadoConexionCorreo.Conectando ? Accepted(estado) : estado;
    }

    /// <summary>Deja de esperar el código: 200 con el estado (Desconectado). Si no se estaba conectando, no cambia nada.</summary>
    [HttpPost("cancelar-conexion")]
    [SoloPc]
    [RequestSizeLimit(PeticionVacia.TamanoMaximo)]
    [ProducesResponseType<EstadoCorreoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public EstadoCorreoDto CancelarConexion(PeticionVacia cuerpo) => Dto(conexion.Cancelar());

    /// <summary>
    /// Quita la cuenta (borra la caché del token y la cuenta apuntada): 200 con el estado. 409 si no se ha podido borrar.
    /// Sin cancelación: un borrado empezado se termina aunque el navegador se vaya.
    /// </summary>
    [HttpPost("desconectar")]
    [SoloPc]
    [RequestSizeLimit(PeticionVacia.TamanoMaximo)]
    [ProducesResponseType<EstadoCorreoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<EstadoCorreoDto> Desconectar(PeticionVacia cuerpo) => Dto(await conexion.DesconectarAsync(CancellationToken.None));

    private EstadoCorreoDto Dto(EstadoCorreo estado) =>
        EstadoCorreoDto.Desde(estado, opciones, disponibilidad.MotivoSoloPc(HttpContext) is null);
}
