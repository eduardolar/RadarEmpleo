using System.ComponentModel.DataAnnotations;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Contratos;

/// <summary>
/// Pedir la preparación del CV (y de la carta) de una candidatura: <c>POST /api/candidaturas/{id}/preparaciones</c>.
/// </summary>
/// <param name="RutaCvPartida">CV .docx del que se parte, como ruta dentro de Curriculum, con «/».</param>
/// <param name="Stack">El <c>&lt;Stack&gt;</c> del nombre del CV («NET», «Angular»…): de 1 a 20 letras o números, sin espacios.
/// Se recorta antes de comprobarlo (<see cref="NombresCandidatura.Stack"/>), así que « NET » vale.</param>
/// <param name="ConCarta">Si además se redacta la carta de presentación.</param>
public sealed record PrepararCandidaturaRequest(
    [Required(ErrorMessage = "Falta el CV de partida."),
     MaxLength(Preparacion.LargoRuta, ErrorMessage = "La ruta del CV de partida no puede tener más de 500 caracteres.")]
    string RutaCvPartida,
    [Required(ErrorMessage = "Falta el stack.")]
    string Stack,
    bool ConCarta)
{
    /// <summary>
    /// Lo más que puede ocupar la petición: la ruta (500 caracteres, hasta 6 bytes cada uno escapados en JSON), el stack y
    /// el resto, con holgura. Lo que pase de aquí da 413 sin leerse.
    /// </summary>
    public const int TamanoMaximo = 8 * 1024;
}

/// <summary>Un CV .docx de Curriculum que se puede usar de partida.</summary>
/// <param name="RutaRelativa">Ruta dentro de Curriculum, con «/»: es lo que se manda en <see cref="PrepararCandidaturaRequest.RutaCvPartida"/>.</param>
/// <param name="Carpeta">Carpeta que lo contiene, con «/» («» para la raíz).</param>
/// <param name="FechaModificacion">Última modificación del archivo (UTC).</param>
/// <param name="TieneCarta">Su carta («Carta_Presentacion_…docx» de la misma candidatura) está en la misma carpeta: sin ella
/// no se puede pedir con carta (400 en <c>conCarta</c>).</param>
public sealed record CvPartidaDto(string RutaRelativa, string NombreArchivo, string Carpeta, DateTime FechaModificacion, bool TieneCarta);

/// <summary>
/// Cómo se llamarán los archivos si se prepara ahora (sin extensión: salen el .docx y el .pdf). Si alguno de los nombres
/// ya está en la carpeta de la semana, los dos llevan el mismo sufijo «_2», «_3»… (el primero libre, hasta «_99»).
/// </summary>
/// <param name="CarpetaSemana">La carpeta de la semana en la que se dejarán («Semana 2026-11-30 (30 nov - 6 dic)»).</param>
/// <param name="Cv">«CV_&lt;Persona&gt;_&lt;Stack&gt;_&lt;Empresa&gt;[_n]», con el stack sugerido o, si no lo hay,
/// «CV_&lt;Persona&gt;_&lt;Empresa&gt;[_n]», sin stack.</param>
/// <param name="Carta">«Carta_Presentacion_&lt;Persona&gt;_&lt;Empresa&gt;[_n]»: siempre lleva texto, aunque no se sugiera carta.</param>
public sealed record NombresPrevistosDto(string CarpetaSemana, string Cv, string Carta);

/// <summary>
/// Lo que propone la app para el diálogo «Preparar CV y carta»: <c>GET /api/candidaturas/{id}/preparaciones/opciones</c>.
/// </summary>
/// <param name="PuedePreparar">Si se puede pedir ahora; si no, <paramref name="Motivo"/> dice por qué.</param>
/// <param name="Motivo">En español, para enseñarlo tal cual (el mismo <c>detail</c> que daría el 409 al pedirla); null si se puede.</param>
/// <param name="CvsPartida">Los CV .docx que se pueden usar, el sugerido primero y luego del más nuevo al más viejo.</param>
/// <param name="RutaCvSugerida">El que propone la app, siempre uno de <paramref name="CvsPartida"/>; null si no hay ninguno.</param>
/// <param name="StackSugerido">El <c>&lt;Stack&gt;</c> de uno de esos CV que sale en el puesto; null si no se sabe.</param>
/// <param name="ConCartaSugerida">El <see cref="CvPartidaDto.TieneCarta"/> del CV sugerido.</param>
/// <param name="EncajeAnalizado">La ficha tiene el encaje y el análisis: sin ellos no se puede preparar.</param>
/// <param name="PreparacionActivaId">La que está en marcha para esta candidatura (solo puede haber una), o null.</param>
public sealed record OpcionesPreparacionDto(
    bool PuedePreparar, string? Motivo, IReadOnlyList<CvPartidaDto> CvsPartida, string? RutaCvSugerida, string? StackSugerido,
    bool ConCartaSugerida, bool EncajeAnalizado, int? PreparacionActivaId, NombresPrevistosDto NombresPrevistos);

/// <summary>Un fallo de la última revisión de los documentos.</summary>
/// <param name="Documento">En qué documento está: <c>CV</c> o <c>Carta</c>.</param>
/// <param name="Tramo">El tramo del documento («p12.t2»), o null si el fallo es del documento entero (por ejemplo, 2 páginas).</param>
/// <param name="Cita">El texto del documento que está mal, tal cual aparece en él (hasta 300 caracteres); null si el
/// fallo es del documento entero y no hay nada que citar.</param>
/// <param name="Problema">Qué está mal (hasta 300).</param>
/// <param name="Arreglo">Cómo se arregla (hasta 300).</param>
public sealed record FalloPreparacionDto(TipoDocumento Documento, string? Tramo, string? Cita, string Problema, string Arreglo);

/// <summary>
/// Algo que el revisor ve mal en una parte del documento que la app no deja cambiar (fechas, contacto, titulaciones…):
/// hay que arreglarlo a mano antes de enviar.
/// </summary>
/// <param name="Documento"><c>CV</c> o <c>Carta</c>; null si el revisor no lo ha dicho.</param>
/// <param name="Tramo">El tramo («p12.t2»), o null si no es de uno concreto.</param>
/// <param name="Texto">Lo que dice el revisor (hasta 300).</param>
public sealed record AvisoAManoDto(TipoDocumento? Documento, string? Tramo, string Texto);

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
/// <param name="VueltasMaximas">2, más una por cada «Corregir otra vez».</param>
/// <param name="CvPartidaRuta">CV del que se partió, como ruta dentro de Curriculum, con «/».</param>
/// <param name="CarpetaSemana">Nombre de la carpeta de la semana en la que se dejan los documentos.</param>
/// <param name="Veredicto">El de la última revisión: <c>Lista</c> o <c>Corregir</c>; null si todavía no se ha revisado.</param>
/// <param name="AceptadaPorEduardo">Está <c>Lista</c> porque Eduardo pulsó «Usarla igualmente»: el veredicto sigue
/// siendo <c>Corregir</c> y los fallos siguen en <paramref name="Fallos"/>.</param>
/// <param name="Fallos">Los de la última revisión (vacía si el veredicto es <c>Lista</c>).</param>
/// <param name="FallosDeReglas">Los <paramref name="Fallos"/> no son del revisor, sino de las reglas de la app (2 páginas,
/// un dato fijo cambiado…): la última vuelta no dejó documentos válidos y por eso <paramref name="PuedeUsarIgualmente"/>
/// es false aunque esté en <c>ConFallos</c>; solo cabe «Corregir otra vez».</param>
/// <param name="Sugerencias">Mejoras opcionales que propone el revisor: no impiden que esté lista.</param>
/// <param name="RevisarAMano">Lo que el revisor ve mal en lo que la app no deja cambiar. Tampoco impide que esté
/// <c>Lista</c>, pero entonces es «Lista, con avisos»: hay que revisarlo a mano antes de enviar.</param>
/// <param name="Cambios">«Lo que ha cambiado» respecto al CV de partida.</param>
/// <param name="Puentes">«Qué decir en la entrevista» de lo que la oferta pide y no se tiene.</param>
/// <param name="Dudas">«Dudas para ti»: lo que el redactor no ha sabido decidir.</param>
/// <param name="Documentos">Los PDF que ha vinculado a la ficha (CV y, si la hay, carta), en el orden en que se vincularon.
/// Vacía hasta que está <c>Lista</c>. Para el visor, <c>GET /api/documentos/{Id}/archivo</c>; <c>RutaRelativa</c> es dónde
/// están en Curriculum (<c>Candidaturas/&lt;CarpetaSemana&gt;/…pdf</c>, con el .docx del mismo nombre al lado). Si en la
/// carpeta ya había otros con ese nombre, llevan el sufijo «_2», «_3»…</param>
/// <param name="CosteUsd">Lo gastado en todos sus pasos.</param>
/// <param name="Error">Mensaje en español de por qué ha fallado; solo en <c>Error</c>.</param>
/// <param name="EstadoAlFallar">En qué paso falló (<c>EnCola</c>, <c>Redactando</c>, <c>Revisando</c> o
/// <c>Corrigiendo</c>): es el que repite «Reintentar». Solo en <c>Error</c>; null en los demás estados.</param>
/// <param name="FechaAlta">Cuándo se pidió.</param>
/// <param name="Inicio">Cuándo empezó a redactar; null si sigue en cola.</param>
/// <param name="FechaEstado">Cuándo entró en su estado actual (para «Revisando desde hace 2 min»).</param>
/// <param name="Fin">Cuándo quedó en reposo; null mientras trabaja.</param>
/// <param name="PuedeCancelar">Se enseña «Cancelar» (<c>POST /api/preparaciones/{id}/cancelar</c>).</param>
/// <param name="PuedeReintentar">Se enseña «Reintentar» (en <c>Error</c>) o «Corregir otra vez» (en
/// <c>ConFallos</c>): los dos son <c>POST /api/preparaciones/{id}/reintentar</c>.</param>
/// <param name="PuedeUsarIgualmente">Se enseña «Usarla igualmente» (<c>POST /api/preparaciones/{id}/usar-igualmente</c>):
/// en <c>ConFallos</c> y sin <paramref name="FallosDeReglas"/>.</param>
/// <param name="PuedeVolverARevisar">Se enseña «Volver a revisar» (<c>POST /api/preparaciones/{id}/volver-a-revisar</c>): en
/// <c>Lista</c>, o en <c>ConFallos</c> sin <paramref name="FallosDeReglas"/>, si no se ha dado ningún documento por corregido a
/// mano («Ya lo he corregido»). La API puede dar 409 igualmente (no es la última
/// de la candidatura, hay un correo preparado…).</param>
/// <param name="RevisandoOtraVez">Está en <c>Revisando</c> por «Volver a revisar» (no tras redactar o corregir): si sale
/// mal o se cancela, vuelve a como estaba.</param>
/// <param name="AvisoRevision">Por qué falló la última «Volver a revisar»; null si no hay nada que
/// contar. Se borra al empezar otro paso, al quedársela así y al dar un documento por corregido.</param>
/// <param name="RevisionCancelada">La última «Volver a revisar» la canceló Eduardo: sigue como estaba, sin nada que avisar (y
/// <paramref name="AvisoRevision"/> es null).</param>
public sealed record PreparacionDto(
    int Id, int CandidaturaId, EstadoPreparacion Estado, bool Activa, int Paso, int Vuelta, int VueltasMaximas,
    string CvPartidaRuta, string Stack, bool ConCarta, string CarpetaSemana,
    VeredictoRevision? Veredicto, bool AceptadaPorEduardo,
    IReadOnlyList<FalloPreparacionDto> Fallos, bool FallosDeReglas, IReadOnlyList<string> Sugerencias, IReadOnlyList<AvisoAManoDto> RevisarAMano,
    IReadOnlyList<string> Cambios, IReadOnlyList<string> Puentes, IReadOnlyList<string> Dudas,
    IReadOnlyList<DocumentoDto> Documentos,
    decimal CosteUsd, string? Error, EstadoPreparacion? EstadoAlFallar,
    DateTime FechaAlta, DateTime? Inicio, DateTime FechaEstado, DateTime? Fin,
    bool PuedeCancelar, bool PuedeReintentar, bool PuedeUsarIgualmente,
    bool PuedeVolverARevisar, bool RevisandoOtraVez, string? AvisoRevision, bool RevisionCancelada)
{
    /// <summary>El <see cref="Error"/> que ve el móvil: el de verdad puede nombrar archivos de Curriculum.</summary>
    public const string ErrorParaElMovil = "Ha fallado. El detalle se ve en el PC.";

    /// <summary>El <see cref="AvisoRevision"/> que ve el móvil: el de verdad puede nombrar archivos de Curriculum.</summary>
    public const string AvisoRevisionParaElMovil = "La última «Volver a revisar» no ha salido bien. El detalle se ve en el PC.";

    /// <summary>
    /// La misma preparación como la ve el móvil (D6 y D7 de la F12): sin acciones, de los archivos solo el nombre (sin su
    /// ruta ni su carpeta de Curriculum), de los fallos sin la cita del documento, y el error y el aviso de la revisión con
    /// un texto fijo (los de verdad pueden nombrar archivos de Curriculum, como <c>FotoCurriculum.Mensaje</c>). Los
    /// cambios, los puentes, las dudas y el veredicto sí van.
    /// </summary>
    public PreparacionDto ParaElMovil() => this with
    {
        Error = Error is null ? null : ErrorParaElMovil,
        AvisoRevision = AvisoRevision is null ? null : AvisoRevisionParaElMovil,
        CvPartidaRuta = CvPartidaRuta[(CvPartidaRuta.LastIndexOf('/') + 1)..],
        Fallos = Fallos.Select(f => f with { Cita = null }).ToList(),
        Documentos = Documentos.Select(d => d with { RutaRelativa = d.NombreArchivo, Carpeta = "" }).ToList(),
        PuedeCancelar = false,
        PuedeReintentar = false,
        PuedeUsarIgualmente = false,
        PuedeVolverARevisar = false
    };
}

/// <summary>
/// «Ya lo he corregido»: <c>POST /api/preparaciones/{id}/documentos/{tipo}/corregido</c>.
/// </summary>
/// <param name="FechaAltaLeida">La <c>fechaAlta</c> del documento (<see cref="DocumentoDto.FechaAlta"/>) que se tenía
/// abierto: es su versión. Obligatoria (400 si falta); si ya no es la misma, 409 <c>PreparacionCambiada</c>.</param>
public sealed record CorregirDocumentoRequest(DateTime? FechaAltaLeida)
{
    /// <summary>Lo más que puede ocupar la petición; lo que pase de aquí da 413 sin leerse.</summary>
    public const int TamanoMaximo = 1024;
}
