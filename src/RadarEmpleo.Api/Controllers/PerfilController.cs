using Microsoft.AspNetCore.Mvc;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Api.Controllers;

/// <summary>
/// El perfil de búsqueda (<c>perfil-busqueda.md</c>): se lee desde cualquier sitio y, solo desde el PC, se cambia una
/// sección cada vez.
/// </summary>
[ApiController]
[Route("api/perfil")]
[Produces("application/json")]
public class PerfilController(PerfilService perfil, DisponibilidadAgentes disponibilidad) : ControllerBase
{
    /// <summary>
    /// El perfil partido en secciones «## », con su hash y si desde aquí se puede editar (y si no, por qué). Devuelve 409
    /// si falta la carpeta Curriculum o el perfil.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<PerfilDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<PerfilDto> Obtener(CancellationToken cancelacion) =>
        perfil.ObtenerAsync(disponibilidad.MotivoEditarPerfil(HttpContext), cancelacion);

    /// <summary>
    /// Cambia el cuerpo de la sección <paramref name="indice"/> (desde 0, en el orden del archivo) y devuelve el perfil como
    /// ha quedado. 400 si el texto no vale o el título no es el de esa sección; 403 si no es desde el PC o editar está
    /// desactivado; 409 si el perfil ha cambiado desde que se leyó o Claude está trabajando.
    /// </summary>
    /// <remarks>
    /// Sin cancelación: un guardado empezado se termina aunque el navegador se vaya. Sin <c>[Consumes]</c> a propósito (daría
    /// el 415 antes que el 403); el 415 de un cuerpo que no es JSON lo da el enlace, después de los filtros.
    /// </remarks>
    [HttpPut("secciones/{indice:int}")]
    [SoloPc]
    [EditarPerfilActivado]
    [ProducesResponseType<PerfilDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<PerfilDto> GuardarSeccion(int indice, GuardarSeccionPerfilDto seccion) => perfil.GuardarSeccionAsync(indice, seccion);
}
