using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Contratos;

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
