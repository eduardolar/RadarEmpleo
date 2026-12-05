using System.ComponentModel.DataAnnotations;

namespace RadarEmpleo.Services.Contratos;

/// <summary>El perfil de búsqueda (<c>perfil-busqueda.md</c>) partido en secciones.</summary>
/// <param name="Titulo">El del primer «# », o «Perfil de búsqueda» si no hay.</param>
/// <param name="FechaModificacion">Última vez que se cambió el archivo (UTC).</param>
/// <param name="Introduccion">Lo que va entre el título y la primera sección (Markdown), o null.</param>
/// <param name="Secciones">Una por cada «## », en el orden del archivo.</param>
/// <param name="Hash">SHA-256 del archivo leído: hay que devolverlo al guardar una sección.</param>
/// <param name="Editable">Si desde esta petición se puede guardar una sección (desde el PC, modo Local y <c>RadarEmpleo:EditarPerfil</c>).</param>
/// <param name="DemasiadoLargo">Si el archivo ya pasa del máximo que la app guarda (60.000 caracteres, contando el BOM, como al guardar).</param>
/// <param name="NoGuardable">
/// Por qué la app no podrá guardar este archivo aunque <paramref name="Editable"/> sea true (pasa de 60.000 caracteres o no
/// está en UTF-8), para decirlo antes de que Eduardo escriba; null si se puede. Lo demás (solo lectura, enlace…) solo se
/// sabe al guardar.
/// </param>
/// <param name="MotivoNoEditable">
/// Por qué no se puede editar el perfil desde aquí, para enseñarlo tal cual: primero lo de la petición (desde el móvil, la
/// demo, editar desactivado) y si no, <paramref name="NoGuardable"/>. Null si se puede.
/// </param>
/// <param name="RespuestasHabituales">La sección «Respuestas habituales de formularios» ya leída (vacía si no existe).</param>
/// <param name="Aviso">Solo al guardar: algo que hay que decir aunque se haya guardado (otro programa lo cambió justo después). Null si nada.</param>
public sealed record PerfilDto(
    string Titulo,
    DateTime FechaModificacion,
    string? Introduccion,
    IReadOnlyList<SeccionPerfilDto> Secciones,
    string Hash,
    bool Editable,
    bool DemasiadoLargo,
    string? NoGuardable,
    string? MotivoNoEditable,
    RespuestasHabitualesDto RespuestasHabituales,
    string? Aviso = null);

/// <summary>Una sección «## » del perfil con su Markdown (sin el título).</summary>
public sealed record SeccionPerfilDto(string Titulo, string Markdown);

/// <summary>El cuerpo nuevo de una sección del perfil.</summary>
/// <param name="Hash">El <see cref="PerfilDto.Hash"/> del perfil que se editó: si el archivo ya es otro, 409.</param>
/// <param name="Titulo">El título de la sección que se editó, para comprobar que el índice es el suyo.</param>
/// <param name="Markdown">El cuerpo nuevo, sin el título (puede ir vacío). Se valida con <c>DocumentoPerfil.ValidarSeccion</c>.</param>
public sealed record GuardarSeccionPerfilDto(
    [Required(ErrorMessage = "Falta el hash del perfil que se ha editado."), MaxLength(100, ErrorMessage = "El hash del perfil no es válido.")] string Hash,
    [Required(ErrorMessage = "Falta el título de la sección."), MaxLength(500, ErrorMessage = "El título de la sección no puede tener más de 500 caracteres.")] string Titulo,
    [Required(AllowEmptyStrings = true, ErrorMessage = "Falta el texto de la sección."),
     MaxLength(Perfil.DocumentoPerfil.MaximoCaracteresSeccion, ErrorMessage = Perfil.DocumentoPerfil.MensajeDemasiadoLarga)] string Markdown);

/// <summary>Una respuesta habitual de formulario: <c>- **Pregunta**: respuesta</c>.</summary>
public sealed record RespuestaHabitualDto(string Pregunta, string Respuesta);

/// <summary>La sección «Respuestas habituales de formularios» del perfil.</summary>
/// <param name="Indice">Su posición en <see cref="PerfilDto.Secciones"/>, o null si el perfil aún no la tiene.</param>
/// <param name="Respuestas">Las respuestas en el orden del archivo.</param>
/// <param name="MotivoSoloTexto">Si tiene líneas que no son respuestas: no se puede editar como lista (se perderían). Null si se puede.</param>
public sealed record RespuestasHabitualesDto(int? Indice, IReadOnlyList<RespuestaHabitualDto> Respuestas, string? MotivoSoloTexto);

/// <summary>Cuerpo de <c>PUT /api/perfil/respuestas-habituales</c>: la lista entera como debe quedar.</summary>
/// <param name="Hash">El <see cref="PerfilDto.Hash"/> del perfil que se editó: si el archivo ya es otro, 409.</param>
/// <param name="Respuestas">Como mucho 40; pregunta ≤200 y respuesta ≤1.000 caracteres, en una línea.</param>
public sealed record GuardarRespuestasHabitualesDto(
    [Required(ErrorMessage = "Falta el hash del perfil que se ha editado."), MaxLength(100, ErrorMessage = "El hash del perfil no es válido.")] string Hash,
    [Required(ErrorMessage = "Falta la lista de respuestas."),
     MaxLength(Perfil.RespuestasHabituales.MaximoRespuestas, ErrorMessage = Perfil.RespuestasHabituales.MensajeDemasiadas)] IReadOnlyList<RespuestaHabitualDto> Respuestas);

/// <summary>Las propuestas de una MejorarPerfil (F14b) para enseñarlas y elegir cuáles guardar.</summary>
/// <param name="EjecucionId">La ejecución de la que salen: la de <c>POST /api/perfil/propuestas/{ejecucionId}/aplicar</c>.</param>
/// <param name="Fecha">Cuándo terminó Claude (UTC).</param>
/// <param name="HashPerfil">El hash del perfil del que salieron: hay que devolverlo al aplicarlas.</param>
/// <param name="Propuestas">Las que se pueden aceptar, en el orden del perfil, con su «antes».</param>
/// <param name="Descartadas">Las que no cumplían las reglas de la app, con su motivo.</param>
/// <param name="Aplicadas">Los ids que ya se guardaron en el perfil (vacía si todavía no).</param>
/// <param name="FechaAplicadas">Cuándo se guardaron (UTC), o null.</param>
/// <param name="PerfilCambiado">El perfil ya no es del que salieron (o no está): sus números de línea ya no valen.</param>
/// <param name="Aplicables">Si desde esta petición se pueden guardar: sin guardar todavía, con el mismo perfil y desde el PC.</param>
/// <param name="MotivoNoAplicables">
/// Por qué no, para enseñarlo tal cual: ya guardadas, el perfil ha cambiado o lo que diga <see cref="PerfilDto.MotivoNoEditable"/>
/// de la petición (desde el móvil, la demo, editar desactivado). Null si se pueden.
/// </param>
public sealed record PropuestasPerfilDto(
    int EjecucionId,
    DateTime Fecha,
    string HashPerfil,
    IReadOnlyList<PropuestaPerfil> Propuestas,
    IReadOnlyList<PropuestaPerfilDescartada> Descartadas,
    IReadOnlyList<int> Aplicadas,
    DateTime? FechaAplicadas,
    bool PerfilCambiado,
    bool Aplicables,
    string? MotivoNoAplicables);

/// <summary>Las propuestas de Claude que Eduardo acepta, para guardarlas en el perfil de una vez.</summary>
/// <param name="Hash">El <see cref="PropuestasPerfilDto.HashPerfil"/>: si el perfil ya es otro, 409.</param>
/// <param name="Ids">Los <see cref="PropuestaPerfil.Id"/> aceptados (vacía: no se guarda nada).</param>
public sealed record AplicarPropuestasPerfilDto(
    [Required(ErrorMessage = "Falta el hash del perfil de las propuestas."), MaxLength(100, ErrorMessage = "El hash del perfil no es válido.")] string Hash,
    [Required(ErrorMessage = "Falta la lista de propuestas aceptadas."),
     MaxLength(Agentes.SalidaMejorarPerfil.MaximoPropuestas, ErrorMessage = "Como mucho se pueden aceptar 15 propuestas.")] IReadOnlyList<int> Ids);
