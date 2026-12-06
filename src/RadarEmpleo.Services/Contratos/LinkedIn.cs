using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Contratos;

// F16 (plan del 06/12/2026): la app nunca hace peticiones a LinkedIn. Lo de LinkedIn lo pega Eduardo y lo que propone
// Claude lo copia él.

/// <summary>
/// «Mejorar mi LinkedIn con Claude» en el Perfil (F16a): <c>POST /api/perfil/linkedin</c>. Lo pegado va al prompt como
/// DATOS, nunca como órdenes; los largos son los de <see cref="LimitesLinkedIn"/>.
/// </summary>
/// <param name="RutaCv">El CV que usa Claude como fuente: la <see cref="CvPartidaDto.RutaRelativa"/> de uno de los que da
/// <c>GET /api/perfil/linkedin/cvs</c>.</param>
/// <param name="Titular">El titular que tiene ahora.</param>
/// <param name="AcercaDe">Su «Acerca de».</param>
/// <param name="Aptitudes">Sus aptitudes, una por elemento.</param>
/// <param name="Experiencia">Los puestos de su experiencia, si quiere (opcional).</param>
public sealed record MejorarLinkedInRequest(string? RutaCv, string? Titular, string? AcercaDe, IReadOnlyList<string?>? Aptitudes,
    IReadOnlyList<PuestoLinkedInRequest?>? Experiencia)
{
    /// <summary>Lo que pase da 413 sin leerse.</summary>
    public const int TamanoMaximo = 64 * 1024;
}

/// <summary>Un puesto de la experiencia de LinkedIn tal como lo pega Eduardo.</summary>
public sealed record PuestoLinkedInRequest(string? Cargo, string? Empresa, string? Texto);

/// <summary>Un puesto de la experiencia ya validado (lo que se guarda y se enseña).</summary>
public sealed record PuestoLinkedInDto(string Cargo, string Empresa, string Texto);

/// <summary>
/// Lo que Eduardo pegó de su LinkedIn, ya validado: se guarda en la BD local con el resultado para enseñar el «antes» y
/// rellenar el formulario la próxima vez.
/// </summary>
public sealed record LinkedInPegadoDto(string Titular, string AcercaDe, IReadOnlyList<string> Aptitudes, IReadOnlyList<PuestoLinkedInDto> Experiencia);

/// <summary>Una propuesta de Claude que ha pasado las comprobaciones de la app, lista para copiar.</summary>
/// <param name="Indice">La aptitud o el puesto de <see cref="LinkedInPegadoDto"/> al que se refiere, desde 1; null en el
/// titular, en el «Acerca de» y al añadir.</param>
/// <param name="Antes">Lo que hay ahora, sacado de lo pegado por la app (nunca de Claude); vacío al añadir.</param>
/// <param name="Despues">El texto nuevo entero; vacío al quitar.</param>
/// <param name="Apoyos">Las frases del CV o del perfil en que se apoya, ya comprobadas.</param>
public sealed record PropuestaLinkedInDto(ApartadoLinkedIn Apartado, AccionLinkedIn Accion, int? Indice, string Antes, string Despues,
    string Porque, IReadOnlyList<string> Apoyos);

/// <summary>Una propuesta que la app no enseña para copiar, con su motivo (texto fijo de la app, nunca de Claude).</summary>
public sealed record PropuestaLinkedInDescartadaDto(ApartadoLinkedIn Apartado, AccionLinkedIn Accion, int? Indice, string Despues, string Motivo);

/// <summary>
/// La última MejorarLinkedIn que terminó bien: <c>GET /api/perfil/linkedin/ultima</c> (también desde el móvil y la demo;
/// 204 si no hay ninguna).
/// </summary>
/// <param name="Fecha">Cuándo terminó Claude (UTC).</param>
/// <param name="CvUsado">La <see cref="CvPartidaDto.RutaRelativa"/> del CV que se usó.</param>
/// <param name="FechaCv">La fecha de modificación de ese CV cuando se usó (UTC).</param>
public sealed record PropuestasLinkedInDto(int EjecucionId, DateTime Fecha, string CvUsado, DateTime FechaCv, LinkedInPegadoDto Pegado,
    IReadOnlyList<PropuestaLinkedInDto> Propuestas, IReadOnlyList<PropuestaLinkedInDescartadaDto> Descartadas);

/// <summary>
/// «Borrador de mensaje al reclutador» desde la ficha (F16b): <c>POST /api/candidaturas/{id}/mensajes</c>. Los datos de la
/// candidatura salen de la BD, nunca del cuerpo.
/// </summary>
/// <param name="Nombre">El de quien lo recibe, si Eduardo lo escribe (la app nunca lo busca); sin él, «Hola:».</param>
/// <param name="Comentario">«Algo que quieras mencionar», opcional; va al prompt como DATOS.</param>
public sealed record MensajeReclutadorRequest(TipoMensajeReclutador? Tipo, string? Nombre, string? Comentario)
{
    /// <summary>Lo que pase da 413 sin leerse.</summary>
    public const int TamanoMaximo = 8 * 1024;
}

/// <summary>El último borrador bueno de un tipo, listo para copiar.</summary>
/// <param name="Nombre">El que escribió Eduardo al pedirlo, o null.</param>
/// <param name="Nota">La de la invitación de conexión (≤ 200 caracteres).</param>
/// <param name="Mensaje">El mensaje para cuando ya estáis conectados (≤ 1.200).</param>
/// <param name="Fecha">Cuándo terminó Claude (UTC).</param>
/// <param name="Enviado">Si Eduardo ya pulsó «Ya lo he mandado» con este borrador.</param>
public sealed record BorradorMensajeDto(int EjecucionId, TipoMensajeReclutador Tipo, string? Nombre, string Nota, string Mensaje,
    DateTime Fecha, bool Enviado);

/// <summary>Los mensajes para LinkedIn de una candidatura: <c>GET /api/candidaturas/{id}/mensajes</c>.</summary>
/// <param name="PuedePedir">Si desde esta petición se puede pedir un borrador (false en el móvil y en la demo).</param>
/// <param name="TiposPosibles">Los que encajan con el estado de la candidatura, el sugerido primero; vacía en Descartada y
/// Cerrada.</param>
/// <param name="Borradores">El último bueno de cada tipo, en el orden de <see cref="TipoMensajeReclutador"/>.</param>
public sealed record MensajesLinkedInDto(int CandidaturaId, bool PuedePedir, IReadOnlyList<TipoMensajeReclutador> TiposPosibles,
    IReadOnlyList<BorradorMensajeDto> Borradores);
