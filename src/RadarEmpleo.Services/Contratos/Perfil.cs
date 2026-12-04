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
