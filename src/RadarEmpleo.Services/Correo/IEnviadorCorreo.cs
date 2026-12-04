namespace RadarEmpleo.Services.Correo;

/// <summary>Un PDF adjunto: su nombre (sin ruta) y los bytes que se mandan.</summary>
public sealed record AdjuntoCorreo(string Nombre, byte[] Contenido);

/// <summary>
/// Un correo listo para salir, ya validado (un solo destinatario, asunto sin saltos, cuerpo en texto): no hay CC, CCO ni
/// «responder a». Su texto solo dice el envío y los adjuntos, para que nunca acaben en el log el destino ni el cuerpo.
/// </summary>
/// <param name="EnvioId">Va en la cabecera <c>X-RadarEmpleo-Envio</c>, para encontrarlo en Enviados.</param>
public sealed record MensajeCorreo(int EnvioId, string Para, string Asunto, string Cuerpo, IReadOnlyList<AdjuntoCorreo> Adjuntos)
{
    public override string ToString() => $"MensajeCorreo {{ EnvioId = {EnvioId}, Adjuntos = {Adjuntos.Count} }}";
}

/// <summary>Cómo ha acabado un envío.</summary>
public enum DesenlaceEnvio
{
    /// <summary>Outlook lo ha aceptado (202).</summary>
    Aceptado,
    /// <summary>Seguro que no ha salido: se puede volver a intentar.</summary>
    Rechazado,
    /// <summary>No se sabe si ha salido: hay que mirarlo en Enviados antes de nada.</summary>
    Desconocido
}

/// <summary>El desenlace de un envío, con un motivo que se puede enseñar.</summary>
/// <param name="Reconectar">El permiso ha caducado: hay que volver a conectar el correo.</param>
/// <param name="CodigoHttp">El código de Graph, si contestó.</param>
/// <param name="IdPeticion">La cabecera <c>request-id</c> de Graph, para el log.</param>
public sealed record ResultadoEnvioCorreo(DesenlaceEnvio Desenlace, string? Motivo, bool Reconectar = false, int? CodigoHttp = null,
    string? IdPeticion = null)
{
    public static ResultadoEnvioCorreo Aceptado(int? codigoHttp = null, string? idPeticion = null) =>
        new(DesenlaceEnvio.Aceptado, null, false, codigoHttp, idPeticion);

    public static ResultadoEnvioCorreo Rechazado(string motivo, bool reconectar = false, int? codigoHttp = null, string? idPeticion = null) =>
        new(DesenlaceEnvio.Rechazado, motivo, reconectar, codigoHttp, idPeticion);

    public static ResultadoEnvioCorreo Desconocido(string motivo, int? codigoHttp = null, string? idPeticion = null) =>
        new(DesenlaceEnvio.Desconocido, motivo, false, codigoHttp, idPeticion);
}

/// <summary>
/// Manda un correo desde la cuenta conectada. No tiene estado ni depende de la conexión: el token llega como parámetro.
/// Nunca reintenta por su cuenta. La implementación real es <see cref="EnviadorGraph"/>; los tests usan
/// <see cref="EnviadorCorreoFalso"/>.
/// </summary>
public interface IEnviadorCorreo
{
    /// <summary>Manda <paramref name="mensaje"/> una vez y dice cómo ha acabado; los fallos de red no salen como excepción.</summary>
    /// <exception cref="OperationCanceledException">Se ha cancelado con <paramref name="cancelacion"/>.</exception>
    Task<ResultadoEnvioCorreo> EnviarAsync(MensajeCorreo mensaje, string tokenAcceso, CancellationToken cancelacion);
}
