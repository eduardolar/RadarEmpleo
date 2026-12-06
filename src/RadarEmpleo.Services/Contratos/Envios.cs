using System.ComponentModel.DataAnnotations;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Contratos;

/// <summary>
/// Preparar el envío de una candidatura: <c>POST /api/candidaturas/{id}/envios</c>. Por <c>Correo</c>, el borrador de la F9;
/// por un portal (<c>LinkedIn</c>, <c>InfoJobs</c>, <c>WebEmpresa</c>), la solicitud que Eduardo envía él mismo (F10a).
/// </summary>
/// <param name="UsarIgualmente">Por un portal, seguir aunque el último análisis diga que la oferta está cerrada.</param>
public sealed record CrearEnvioRequest([Required(ErrorMessage = "Falta el canal del envío.")] CanalEnvio? Canal,
    bool UsarIgualmente = false)
{
    /// <summary>Lo más que puede ocupar el cuerpo (<c>{"canal":"Correo"}</c>): lo que pase de aquí da 413 sin leerse.</summary>
    public const int TamanoMaximo = 1024;
}

/// <summary>
/// Cambiar el borrador de un correo: <c>PUT /api/envios/{id}/correo</c>. El cliente nunca manda rutas ni la cuenta «De»
/// (la pone el servidor): solo elige qué PDF de la preparación van adjuntos, y lo único que puede quitar es la carta.
/// </summary>
/// <param name="Para">Una sola dirección; vacía se admite en el borrador, no al enviar.</param>
/// <param name="AdjuntosIds">Los <c>documentoId</c> que van adjuntos: el CV siempre y, si se quiere, la carta.</param>
/// <param name="HashResumen">El <see cref="EnvioDto.HashResumen"/> del borrador que se estaba viendo: si ya no es el actual,
/// 409 <c>ResumenCambiado</c>.</param>
public sealed record EditarCorreoEnvioRequest(
    string? Para,
    string? Asunto,
    string? Cuerpo,
    [Required(ErrorMessage = "Faltan los adjuntos.")] IReadOnlyList<int>? AdjuntosIds,
    [Required(ErrorMessage = "Falta el resumen del correo que estabas viendo.")] string? HashResumen)
{
    /// <summary>
    /// Lo más que puede ocupar el cuerpo: el del correo (5.000 caracteres) aunque llegue todo escapado en el JSON, más lo
    /// demás. Lo que pase de aquí da 413 sin leerse.
    /// </summary>
    public const int TamanoMaximo = 64 * 1024;
}

/// <summary>«Enviar correo»: <c>POST /api/envios/{id}/confirmar</c>. Solo el resumen de lo que se vio, nada más del correo.</summary>
/// <param name="HashResumen">El <see cref="EnvioDto.HashResumen"/> de la vista previa que se estaba viendo.</param>
public sealed record ConfirmarEnvioRequest(
    [Required(ErrorMessage = "Falta el resumen del correo que estabas viendo.")] string? HashResumen)
{
    /// <summary>Lo más que puede ocupar el cuerpo: lo que pase de aquí da 413 sin leerse.</summary>
    public const int TamanoMaximo = 1024;
}

/// <summary>«Ya la he enviado» de una solicitud por portal: <c>POST /api/envios/{id}/ya-la-he-enviado</c>.</summary>
/// <param name="HashResumen">El <see cref="EnvioDto.HashResumen"/> de la hoja que se estaba viendo.</param>
/// <param name="TextoConfirmacion">Lo que dice el portal al solicitar, si Eduardo lo pega (opcional, ≤200).</param>
public sealed record YaLaHeEnviadoRequest(
    [Required(ErrorMessage = "Falta el resumen de la solicitud que estabas viendo.")] string? HashResumen,
    string? TextoConfirmacion = null)
{
    /// <summary>Lo más que puede ocupar el cuerpo: lo que pase de aquí da 413 sin leerse.</summary>
    public const int TamanoMaximo = 4 * 1024;
}

/// <summary>Los canales que se ofrecen para enviar una candidatura: <c>GET /api/candidaturas/{id}/envios/canales</c>.</summary>
/// <param name="CanalPrevisto">El de su última preparación Lista (el que dedujo la F8, o el correo); null si no hay ninguna.</param>
/// <param name="CanalSugerido">El que dice el enlace de la oferta (LinkedIn, InfoJobs, la web de la empresa o el correo): solo una propuesta.</param>
/// <param name="Permitidos">Los que admite crear: esos dos y siempre el correo, sin repetir.</param>
public sealed record CanalesEnvioDto(CanalEnvio? CanalPrevisto, CanalEnvio CanalSugerido, IReadOnlyList<CanalEnvio> Permitidos);

/// <summary>Una respuesta habitual de formularios del perfil, para copiarla en la hoja.</summary>
public sealed record RespuestaHojaDto(string Pregunta, string Respuesta);

/// <summary>
/// La hoja de una solicitud por portal (<c>GET /api/envios/{id}/hoja</c>): lo que Eduardo necesita para solicitar él mismo.
/// </summary>
/// <param name="Enlace">El de la oferta, con https: se abre en otra pestaña, nunca solo.</param>
/// <param name="TextoCarta">La carta sin formato, sacada de su .docx; null sin carta o si no se ha podido leer (con su aviso).</param>
/// <param name="Avisos">En español, para enseñarlos tal cual (la misma empresa hace poco, la oferta cerrada, la carta).</param>
/// <param name="HashResumen">El que se devuelve en «Ya la he enviado».</param>
/// <param name="PuedeDecirQueLaEnviaste">Pendiente (LoTerminasTu); la API lo pone a false fuera del PC.</param>
public sealed record HojaSolicitudDto(int EnvioId, CanalEnvio Canal, string Enlace, IReadOnlyList<AdjuntoEnvioDto> Adjuntos,
    string? TextoCarta, IReadOnlyList<RespuestaHojaDto> RespuestasHabituales, IReadOnlyList<string> Avisos, string HashResumen,
    bool PuedeDecirQueLaEnviaste)
{
    /// <summary>
    /// La misma hoja sin acciones: como la ve quien no puede cambiar nada (el móvil, la demo, otra web). Con
    /// <paramref name="sinContenido"/> (el móvil en modo Local, D7 de la F12), además sin el texto de la carta.
    /// </summary>
    public HojaSolicitudDto SoloLectura(bool sinContenido) =>
        this with { PuedeDecirQueLaEnviaste = false, TextoCarta = sinContenido ? null : TextoCarta };
}

/// <summary>Qué es un adjunto: el front sabe cuál es la carta sin mirar el nombre.</summary>
public enum TipoAdjunto
{
    Cv,
    Carta
}

/// <summary>Un PDF adjunto a un envío, como lo enseña la vista previa (para el visor, <c>GET /api/documentos/{id}/archivo</c>).</summary>
/// <param name="Tipo">El del documento de la ficha; null si ya no está en ella o no es un CV ni una carta.</param>
public sealed record AdjuntoEnvioDto(int DocumentoId, string Nombre, long Bytes, TipoAdjunto? Tipo);

/// <summary>
/// Un envío de una candidatura (F9: un correo en modo Manual), como lo enseñan la vista previa y la ficha. Los enums van
/// como texto y las fechas en UTC con «Z». Las listas nunca son null.
/// </summary>
/// <param name="Para">La dirección de destino; vacía mientras no se escribe (así no se puede enviar).</param>
/// <param name="Adjuntos">Los que van adjuntos.</param>
/// <param name="AdjuntosDisponibles">Los que se pueden adjuntar (el CV y la carta vigentes de la preparación), vayan o no:
/// así, tras quitar la carta, se puede volver a poner. Su tamaño es el del disco ahora (0 si no está), o el guardado si va
/// adjunto.</param>
/// <param name="HashResumen">Se devuelve al editar y al confirmar: si ya no es el actual, 409 <c>ResumenCambiado</c>.</param>
/// <param name="Avisos">En español, para enseñarlos tal cual (la misma empresa hace poco, el modo prueba).</param>
/// <param name="Error">Por qué no salió o por qué no se sabe, en español.</param>
/// <param name="CuentaRemitente">La cuenta de «De» (la conectada al hacer o editar la vista previa); null si no había ninguna.</param>
/// <param name="Cuerpo">El texto del correo; null por el móvil en modo Local (suele llevar la carta: D7 de la F12).</param>
/// <param name="PuedeEditar">En EsperaTuOk. Los cuatro <c>Puede…</c> los pone a false la API fuera del PC.</param>
public sealed record EnvioDto(
    int Id, int CandidaturaId, int PreparacionId, CanalEnvio Canal, ModoEnvio Modo, EstadoEnvio Estado,
    string Para, string Asunto, string? Cuerpo, IReadOnlyList<AdjuntoEnvioDto> Adjuntos,
    IReadOnlyList<AdjuntoEnvioDto> AdjuntosDisponibles, string HashResumen,
    IReadOnlyList<string> Avisos, string? Error, string? CuentaRemitente,
    DateTime FechaAlta, DateTime FechaEstado, DateTime? ConfirmadoEn, DateTime? FechaEnvio, string? TextoConfirmacion,
    bool PuedeEditar, bool PuedeConfirmar, bool PuedeCancelar, bool PuedeMarcarEnviada, bool PuedeDecirQueLaEnviaste = false)
{
    /// <summary>
    /// El mismo envío sin ninguna acción: como lo ve quien no puede cambiarlo (el móvil, la demo, otra web). Con
    /// <paramref name="sinContenido"/> (el móvil en modo Local, D7 de la F12), además sin el texto del correo.
    /// </summary>
    public EnvioDto SoloLectura(bool sinContenido) =>
        this with { PuedeEditar = false, PuedeConfirmar = false, PuedeCancelar = false, PuedeMarcarEnviada = false,
            PuedeDecirQueLaEnviaste = false, Cuerpo = sinContenido ? null : Cuerpo };
}

/// <summary>
/// Un envío en una lista (<c>GET /api/envios</c> y «Esperan tu OK» de <c>GET /api/panel/hoy</c>): solo de quién es, por dónde
/// va y cómo está, sin el correo, los adjuntos ni la cuenta (eso, en <c>GET /api/envios/{id}</c>). Se ve igual desde el PC
/// y desde el móvil, que lo enseña con «Confírmalo en el PC».
/// </summary>
/// <param name="FechaEstado">Cuándo entró en su <paramref name="Estado"/> (UTC con «Z»).</param>
public sealed record EnvioResumenDto(int Id, int CandidaturaId, string Empresa, string Puesto, CanalEnvio Canal, EstadoEnvio Estado,
    DateTime FechaEstado);
