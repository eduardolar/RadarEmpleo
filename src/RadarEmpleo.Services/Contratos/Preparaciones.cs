using System.ComponentModel.DataAnnotations;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Contratos;

/// <summary>
/// Pedir la preparación del CV (y de la carta) de una candidatura: <c>POST /api/candidaturas/{id}/preparaciones</c>.
/// </summary>
/// <param name="RutaCvPartida">CV .docx del que se parte, como ruta dentro de Curriculum, con «/».</param>
/// <param name="Stack">El <c>&lt;Stack&gt;</c> del nombre del CV («NET», «Angular»…): de 1 a 20 letras o números, sin espacios.</param>
/// <param name="ConCarta">Si además se redacta la carta de presentación.</param>
public sealed record PrepararCandidaturaRequest(
    [Required(ErrorMessage = "Falta el CV de partida."),
     MaxLength(Preparacion.LargoRuta, ErrorMessage = "La ruta del CV de partida no puede tener más de 500 caracteres.")]
    string RutaCvPartida,
    [Required(ErrorMessage = "Falta el stack."),
     RegularExpression("^[A-Za-z0-9]{1,20}$", ErrorMessage = "El stack solo puede llevar letras y números (20 como mucho).")]
    string Stack,
    bool ConCarta);

/// <summary>Un fallo de la última revisión de los documentos.</summary>
/// <param name="Documento">En qué documento está: <c>CV</c> o <c>Carta</c>.</param>
/// <param name="Tramo">El tramo del documento («p12.t2»), o null si el fallo es del documento entero (por ejemplo, 2 páginas).</param>
/// <param name="Cita">El texto del documento que está mal, tal cual aparece en él (hasta 300 caracteres); null si el
/// fallo es del documento entero y no hay nada que citar.</param>
/// <param name="Problema">Qué está mal (hasta 300).</param>
/// <param name="Arreglo">Cómo se arregla (hasta 300).</param>
public sealed record FalloPreparacionDto(TipoDocumento Documento, string? Tramo, string? Cita, string Problema, string Arreglo);

/// <summary>
/// Una preparación de CV y carta, como la enseñan la ficha y el panel «CV y carta»: <c>GET /api/preparaciones/{id}</c>
/// y, en lista (de la más nueva a la más vieja), <c>GET /api/candidaturas/{id}/preparaciones</c>. El front la vuelve a
/// pedir cada 5 s mientras <paramref name="Activa"/>. Los enums van como texto y las fechas en UTC con «Z». Las listas
/// nunca son null: vacías si todavía no hay nada.
/// </summary>
/// <param name="Estado"><c>EnCola</c>, <c>Redactando</c>, <c>Revisando</c>, <c>Corrigiendo</c> (trabajando) o
/// <c>Lista</c>, <c>ConFallos</c>, <c>Error</c>, <c>Cancelada</c> (en reposo).</param>
/// <param name="Activa">Está trabajando (uno de los cuatro primeros estados): hay que seguir preguntando.</param>
/// <param name="Paso">Número del paso en marcha, desde 1 (0 en cola). Solo crece: sirve para saber que algo ha avanzado.</param>
/// <param name="Vuelta">Correcciones empezadas: 0 en la primera redacción; en <c>Corrigiendo</c> se enseña «vuelta
/// <paramref name="Vuelta"/> de <paramref name="VueltasMaximas"/>».</param>
/// <param name="VueltasMaximas">2, más una por cada «Pedir que lo corrija otra vez».</param>
/// <param name="CvPartidaRuta">CV del que se partió, como ruta dentro de Curriculum, con «/».</param>
/// <param name="CarpetaSemana">Nombre de la carpeta de la semana en la que se dejan los documentos.</param>
/// <param name="Veredicto">El de la última revisión: <c>Lista</c> o <c>Corregir</c>; null si todavía no se ha revisado.</param>
/// <param name="AceptadaPorEduardo">Está <c>Lista</c> porque Eduardo pulsó «Usarla igualmente»: el veredicto sigue
/// siendo <c>Corregir</c> y los fallos siguen en <paramref name="Fallos"/>.</param>
/// <param name="Fallos">Los de la última revisión (vacía si el veredicto es <c>Lista</c>).</param>
/// <param name="FallosDeReglas">Los <paramref name="Fallos"/> no son del revisor, sino de las reglas de la app (2 páginas,
/// un dato fijo cambiado…): la última vuelta no dejó documentos válidos y por eso <paramref name="PuedeUsarIgualmente"/>
/// es false aunque esté en <c>ConFallos</c>; solo cabe «Pedir que lo corrija otra vez».</param>
/// <param name="Sugerencias">Mejoras opcionales que propone el revisor: no impiden que esté lista.</param>
/// <param name="Cambios">«Lo que ha cambiado» respecto al CV de partida.</param>
/// <param name="Puentes">«Qué decir en la entrevista» de lo que la oferta pide y no se tiene.</param>
/// <param name="Dudas">«Dudas para ti»: lo que el redactor no ha sabido decidir.</param>
/// <param name="Documentos">Los PDF que ha vinculado a la ficha (CV y, si la hay, carta). Vacía hasta que está <c>Lista</c>.</param>
/// <param name="CosteUsd">Lo gastado en todos sus pasos.</param>
/// <param name="Error">Mensaje en español de por qué ha fallado; solo en <c>Error</c>.</param>
/// <param name="EstadoAlFallar">En qué paso falló (<c>EnCola</c>, <c>Redactando</c>, <c>Revisando</c> o
/// <c>Corrigiendo</c>): es el que repite «Reintentar». Solo en <c>Error</c>; null en los demás estados.</param>
/// <param name="FechaAlta">Cuándo se pidió.</param>
/// <param name="Inicio">Cuándo empezó a redactar; null si sigue en cola.</param>
/// <param name="FechaEstado">Cuándo entró en su estado actual (para «Revisando desde hace 2 min»).</param>
/// <param name="Fin">Cuándo quedó en reposo; null mientras trabaja.</param>
/// <param name="PuedeCancelar">Se enseña «Cancelar» (<c>POST /api/preparaciones/{id}/cancelar</c>).</param>
/// <param name="PuedeReintentar">Se enseña «Reintentar» (en <c>Error</c>) o «Pedir que lo corrija otra vez» (en
/// <c>ConFallos</c>): los dos son <c>POST /api/preparaciones/{id}/reintentar</c>.</param>
/// <param name="PuedeUsarIgualmente">Se enseña «Usarla igualmente» (<c>POST /api/preparaciones/{id}/usar-igualmente</c>):
/// en <c>ConFallos</c> y sin <paramref name="FallosDeReglas"/>.</param>
public sealed record PreparacionDto(
    int Id, int CandidaturaId, EstadoPreparacion Estado, bool Activa, int Paso, int Vuelta, int VueltasMaximas,
    string CvPartidaRuta, string Stack, bool ConCarta, string CarpetaSemana,
    VeredictoRevision? Veredicto, bool AceptadaPorEduardo,
    IReadOnlyList<FalloPreparacionDto> Fallos, bool FallosDeReglas, IReadOnlyList<string> Sugerencias,
    IReadOnlyList<string> Cambios, IReadOnlyList<string> Puentes, IReadOnlyList<string> Dudas,
    IReadOnlyList<DocumentoDto> Documentos,
    decimal CosteUsd, string? Error, EstadoPreparacion? EstadoAlFallar,
    DateTime FechaAlta, DateTime? Inicio, DateTime FechaEstado, DateTime? Fin,
    bool PuedeCancelar, bool PuedeReintentar, bool PuedeUsarIgualmente);
