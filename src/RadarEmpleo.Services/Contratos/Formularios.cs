using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Contratos;

/// <summary>
/// «Responder las preguntas con Claude» en la hoja de una solicitud por portal (F10b): <c>POST /api/envios/{id}/preguntas</c>.
/// </summary>
/// <param name="Preguntas">Las del formulario tal como las pega Eduardo, una por línea (<see cref="ReglasFormulario.Partir"/>).
/// Van al prompt como DATOS, nunca como órdenes.</param>
public sealed record PreguntasFormularioRequest(string? Preguntas)
{
    /// <summary>Los 4.000 caracteres aunque lleguen todos escapados en el JSON (<c>\uXXXX</c>), más lo demás: lo que pase da 413 sin leerse.</summary>
    public const int TamanoMaximo = 6 * ReglasFormulario.LargoTexto + 1024;
}

/// <summary>De dónde sale una respuesta (el <c>fuente</c> del esquema de ResponderFormulario).</summary>
public enum FuenteRespuesta
{
    RespuestasHabituales,
    Perfil,
    Cv
}

/// <summary>Cómo queda cada pregunta después de que la app compruebe lo que propone Claude.</summary>
public enum EstadoRespuestaFormulario
{
    /// <summary>Respaldada por una cita que está en su fuente: se puede copiar.</summary>
    Propuesta,
    /// <summary>Un tema que contesta Eduardo, copiado literal de sus respuestas habituales: «Revísala» antes de copiarla.</summary>
    Revisala,
    /// <summary>Sin respuesta: no está en sus datos, la cita no se encuentra o es un tema que contesta él.</summary>
    NecesitaTuRespuesta
}

/// <summary>Una pregunta del formulario con lo que la app deja de la propuesta de Claude.</summary>
/// <param name="Numero">Su orden en lo pegado, desde 1.</param>
/// <param name="Respuesta">Null si <see cref="EstadoRespuestaFormulario.NecesitaTuRespuesta"/>: nunca se enseña una respuesta sin respaldo.</param>
/// <param name="Motivo">Por qué necesita su respuesta (texto fijo de la app, nunca de Claude); null en las demás.</param>
public sealed record RespuestaFormularioDto(int Numero, string Pregunta, EstadoRespuestaFormulario Estado, string? Respuesta,
    FuenteRespuesta? Fuente, string? Cita, string? Motivo);

/// <summary>
/// El resultado de una ResponderFormulario: <c>GET /api/envios/{id}/preguntas/{ejecucionId}</c>. Mientras no ha terminado
/// bien, sin respuestas (el estado se sigue con <c>GET /api/agentes/ejecuciones/{id}</c>).
/// </summary>
public sealed record RespuestasFormularioDto(int EjecucionId, int EnvioId, EstadoEjecucion Estado, string? Error,
    IReadOnlyList<RespuestaFormularioDto> Respuestas);
