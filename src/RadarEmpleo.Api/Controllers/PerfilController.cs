using Microsoft.AspNetCore.Mvc;
using RadarEmpleo.Api.Errores;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Api.Controllers;

/// <summary>
/// El perfil de búsqueda (<c>perfil-busqueda.md</c>): se lee desde cualquier sitio y, solo desde el PC, se cambia una
/// sección cada vez o se guardan las propuestas de Claude que Eduardo acepta.
/// </summary>
[ApiController]
[Route("api/perfil")]
[Produces("application/json")]
public class PerfilController(PerfilService perfil, PropuestasPerfilService propuestas, DisponibilidadAgentes disponibilidad) : ControllerBase
{
    /// <summary>El <c>detail</c> del 404 de una mejora que no existe.</summary>
    public const string MensajeMejoraNoEncontrada = "Ya no se encuentran estas propuestas de Claude.";

    /// <summary>Lo más que ocupa el cuerpo de aplicar: un hash y hasta 15 números.</summary>
    public const int TamanoMaximoAplicar = 4096;

    /// <summary>Lo más que ocupa el cuerpo de guardar las respuestas habituales: 40 de 1.200 caracteres, con holgura para el JSON.</summary>
    public const int TamanoMaximoRespuestas = 128 * 1024;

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

    /// <summary>
    /// Deja la sección «Respuestas habituales de formularios» con la lista enviada (la crea al final si no existe) y devuelve
    /// el perfil como ha quedado. 400, 403 y 409 como <see cref="GuardarSeccion"/>.
    /// </summary>
    /// <remarks>
    /// Sin cancelación ni <c>[Consumes]</c>, como <see cref="GuardarSeccion"/>. El parámetro no se llama «respuestas»: el
    /// error de la propiedad <c>Respuestas</c> tendría la misma clave y <c>RespuestasValidacion</c> lo tomaría por un cuerpo
    /// que falta.
    /// </remarks>
    [HttpPut("respuestas-habituales")]
    [RequestSizeLimit(TamanoMaximoRespuestas)]
    [SoloPc]
    [EditarPerfilActivado]
    [ProducesResponseType<PerfilDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public Task<PerfilDto> GuardarRespuestasHabituales(GuardarRespuestasHabitualesDto lista) =>
        perfil.GuardarRespuestasHabitualesAsync(lista);

    /// <summary>
    /// Las propuestas de la última «Mejorar el perfil» que terminó bien, con su «antes», las descartadas y si todavía se
    /// pueden guardar. 204 sin cuerpo si todavía no hay ninguna (no es un error: al abrir Perfil y Ajustes es lo normal).
    /// </summary>
    [HttpGet("propuestas")]
    [ProducesResponseType<PropuestasPerfilDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult<PropuestasPerfilDto>> UltimasPropuestas(CancellationToken cancelacion) =>
        await propuestas.ObtenerAsync(null, disponibilidad.MotivoEditarPerfil(HttpContext), cancelacion) is { } dto
            ? dto
            : NoContent();

    /// <summary>
    /// Las propuestas de la ejecución <paramref name="ejecucionId"/> de «Mejorar el perfil». 404 si no existe o es de otra
    /// tarea; 409 (<c>codigo</c> «SinPropuestas») si todavía no ha terminado o terminó mal.
    /// </summary>
    [HttpGet("propuestas/{ejecucionId:int}")]
    [ProducesResponseType<PropuestasPerfilDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PropuestasPerfilDto>> Propuestas(int ejecucionId, CancellationToken cancelacion) =>
        await propuestas.ObtenerAsync(ejecucionId, disponibilidad.MotivoEditarPerfil(HttpContext), cancelacion) is { } dto
            ? dto
            : RespuestasValidacion.NoEncontrado(MensajeMejoraNoEncontrada);

    /// <summary>
    /// Guarda en el perfil, de una vez, las propuestas aceptadas y devuelve el perfil como ha quedado (con la lista vacía, sin
    /// tocar nada). 400 si un id no es de esta mejora o está repetido, o si juntas dejan mal una sección; 403 como al
    /// guardar una sección; 404 si la mejora no existe; 409 si el perfil ha cambiado desde que Claude lo leyó
    /// («PerfilCambiado»), ya se guardaron («PropuestasYaAplicadas»), no tiene propuestas («SinPropuestas») o lo que dé
    /// guardar el perfil («PerfilOcupado», «PerfilNoGuardable», «GuardadoSinComprobar»).
    /// </summary>
    /// <remarks>Sin cancelación ni <c>[Consumes]</c>, como <see cref="GuardarSeccion"/>.</remarks>
    [HttpPost("propuestas/{ejecucionId:int}/aplicar")]
    [RequestSizeLimit(TamanoMaximoAplicar)]
    [SoloPc]
    [EditarPerfilActivado]
    [ProducesResponseType<PerfilDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<ActionResult<PerfilDto>> AplicarPropuestas(int ejecucionId, AplicarPropuestasPerfilDto aceptadas) =>
        await propuestas.AplicarAsync(ejecucionId, aceptadas) is { } dto
            ? dto
            : RespuestasValidacion.NoEncontrado(MensajeMejoraNoEncontrada);
}
