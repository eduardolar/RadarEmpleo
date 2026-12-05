using RadarEmpleo.Services;

namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// <see cref="IBotonCorregir"/> de la petición en curso: lo mismo que <c>agentesDisponibles</c> de <c>/api/sistema/info</c>
/// (<see cref="DisponibilidadAgentes.Motivo"/> sin motivo), que es lo que mira el front para enseñar el botón. Sin
/// petición, false: mejor no nombrar el botón que prometer uno que no está.
/// </summary>
public sealed class BotonCorregirPeticion(IHttpContextAccessor accesor, DisponibilidadAgentes disponibilidad) : IBotonCorregir
{
    public bool Disponible => accesor.HttpContext is { } http && disponibilidad.Motivo(http) is null;
}
