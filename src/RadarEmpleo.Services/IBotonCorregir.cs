namespace RadarEmpleo.Services;

/// <summary>
/// Si quien pregunta tiene «Ya lo he corregido» (<see cref="DocumentoCorregidoService"/>) en la ficha: el front solo lo
/// enseña con los agentes disponibles (encendidos, en modo Local y desde el PC), así que depende del canal de cada
/// petición. Lo usa <see cref="EnviosService"/> para no nombrar un botón que no está (<see cref="EnviosService.TextoAvisoAMano"/>).
/// Se inyecta en vez de pasar un indicador a cada método porque los avisos se montan al final de casi todos (también
/// tras mandar el correo), y así solo la API, que conoce la petición, decide.
/// </summary>
public interface IBotonCorregir
{
    /// <summary>True si en esta petición se puede pulsar «Ya lo he corregido»; sin petición (al arrancar, en una tarea), false.</summary>
    bool Disponible { get; }
}
