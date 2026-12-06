namespace RadarEmpleo.Services.Contratos;

/// <summary>De qué dato de la persona sale una cita (el <c>fuente</c> de cada apoyo del esquema de PrepararEntrevista).</summary>
public enum FuenteApoyo
{
    Cv,
    Perfil,
    Carta
}

/// <summary>El tema de una pregunta probable (el <c>tema</c> del esquema). Condiciones: salario, disponibilidad, incorporación y modalidad.</summary>
public enum TemaPreguntaEntrevista
{
    Trayectoria,
    Proyecto,
    Motivacion,
    Equipo,
    Fortalezas,
    Errores,
    Condiciones,
    Ingles
}

/// <summary>Cómo queda lo que habla de la persona (la presentación y cada respuesta) después de que la app lo compruebe.</summary>
public enum EstadoRespuestaGuia
{
    /// <summary>Respaldada por sus citas, que están letra a letra en el CV, el perfil o la carta.</summary>
    Lista,
    /// <summary>Sin respuesta: Claude no la apoyó en sus datos o la app la ha quitado. «Prepárala tú».</summary>
    PreparalaTu
}

/// <summary>Un trozo del CV, del perfil o de la carta, letra a letra, en el que se apoya una respuesta.</summary>
public sealed record ApoyoGuiaDto(FuenteApoyo Fuente, string Cita);

/// <summary>La presentación de un minuto.</summary>
/// <param name="Texto">Null si <see cref="EstadoRespuestaGuia.PreparalaTu"/>: nunca se enseña un texto sin respaldo.</param>
/// <param name="Motivo">Por qué la tiene que preparar la persona (texto fijo de la app, nunca de Claude); null si está lista.</param>
public sealed record PresentacionGuiaDto(EstadoRespuestaGuia Estado, string? Texto, IReadOnlyList<ApoyoGuiaDto> Apoyos, string? Motivo);

/// <summary>Una pregunta probable de la entrevista con su respuesta, si la hay.</summary>
/// <param name="Respuesta">Null si <see cref="EstadoRespuestaGuia.PreparalaTu"/>.</param>
/// <param name="Motivo">Texto fijo de la app; null si está lista.</param>
public sealed record PreguntaGuiaDto(string Pregunta, TemaPreguntaEntrevista Tema, EstadoRespuestaGuia Estado, string? Respuesta,
    IReadOnlyList<ApoyoGuiaDto> Apoyos, string? Motivo);

/// <summary>Un requisito de la oferta que la persona no tiene y cómo contarlo.</summary>
/// <param name="CitaOferta">La frase de la oferta que lo pide, solo si está letra a letra en ella; null si no.</param>
/// <param name="Respuesta">El puente desde lo que sí tiene; null si <see cref="EstadoRespuestaGuia.PreparalaTu"/>.</param>
/// <param name="Motivo">Texto fijo de la app; null si está lista.</param>
public sealed record HuecoGuiaDto(string Requisito, string? CitaOferta, EstadoRespuestaGuia Estado, string? Respuesta,
    IReadOnlyList<ApoyoGuiaDto> Apoyos, string? Motivo);

/// <summary>Una pregunta técnica del stack de la oferta para practicar, con su respuesta modelo.</summary>
public sealed record TecnicaGuiaDto(string Tema, string Pregunta, string Respuesta);

/// <summary>Un ejercicio opcional (prueba de código o de diseño) con su pista.</summary>
public sealed record EjercicioGuiaDto(string Enunciado, string Pista);

/// <summary>
/// La guía de una PrepararEntrevista (F15) ya comprobada por la app: lo que se enseña en la ficha (PC, móvil y demo) y lo
/// que se escribe en el <c>.md</c> y el PDF.
/// </summary>
/// <param name="OfertaLeida">Claude tuvo el texto de la oferta (pegado o descargado); si no, las técnicas salen del puesto y del análisis.</param>
/// <param name="ConCv">Claude tuvo el texto del CV que se mandó; si no, las respuestas salen solo del perfil.</param>
/// <param name="HashCv">SHA-256 del texto del CV que vio Claude; null sin CV.</param>
/// <param name="HashPerfil">SHA-256 del perfil que vio Claude.</param>
public sealed record GuiaEntrevistaDto(
    PresentacionGuiaDto Presentacion,
    IReadOnlyList<PreguntaGuiaDto> Preguntas,
    IReadOnlyList<HuecoGuiaDto> Huecos,
    IReadOnlyList<TecnicaGuiaDto> Tecnicas,
    IReadOnlyList<EjercicioGuiaDto> Ejercicios,
    IReadOnlyList<string> ParaElEntrevistador,
    bool OfertaLeida,
    bool ConCv,
    string? HashCv,
    string? HashPerfil);

/// <summary>Los archivos que escribió la app con la guía, con rutas relativas a Curriculum y con «/» (nunca absolutas).</summary>
/// <param name="RutaPdf">Null si no se pudo hacer el PDF (Word): «Guardar otra vez» lo repite sin Claude.</param>
/// <param name="DocumentoId">El documento «Guía de entrevista» de la ficha con el PDF; null sin PDF.</param>
public sealed record ArchivosGuiaDto(string RutaMarkdown, string? RutaPdf, int? DocumentoId);

/// <summary>Lo que guarda el <c>ResultadoJson</c> de una PrepararEntrevista que terminó bien.</summary>
/// <param name="Archivo">Null si no se pudo escribir en Curriculum: la guía se queda y «Guardar otra vez» la escribe.</param>
/// <param name="Avisos">Frases para enseñar («Sin el texto de la oferta…», «Sin el CV enviado…»).</param>
public sealed record ResultadoGuiaEntrevista(GuiaEntrevistaDto Guia, ArchivosGuiaDto? Archivo, IReadOnlyList<string> Avisos);

/// <summary>
/// La última guía de una candidatura: <c>GET /api/candidaturas/{id}/guia-entrevista</c> (204 si no hay). Sin filtro de canal:
/// la leen también el móvil y la demo, así que no lleva rutas absolutas.
/// </summary>
/// <param name="Fecha">Cuándo terminó la ejecución que la preparó, en UTC.</param>
public sealed record GuiaEntrevistaVistaDto(int EjecucionId, int CandidaturaId, DateTime Fecha, GuiaEntrevistaDto Guia, ArchivosGuiaDto? Archivo,
    IReadOnlyList<string> Avisos);
