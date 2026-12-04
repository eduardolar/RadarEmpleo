namespace RadarEmpleo.Services.Correo;

/// <summary>En qué punto está la conexión con la cuenta de correo.</summary>
public enum EstadoConexionCorreo
{
    /// <summary>Falta <c>Correo:ClientId</c>.</summary>
    SinConfigurar,
    Desconectado,
    /// <summary>Esperando a que Eduardo escriba el código en microsoft.com/link.</summary>
    Conectando,
    Conectado,
    /// <summary>Había cuenta, pero Microsoft pide volver a iniciar sesión.</summary>
    Caducado,
    /// <summary>El último intento de conectar no ha salido (<see cref="EstadoCorreo.Motivo"/> dice por qué).</summary>
    Error
}

/// <summary>
/// La foto de la conexión que se puede enseñar. Nunca lleva el token. <see cref="Codigo"/> es el código que Eduardo
/// escribe en microsoft.com/link: se enseña, pero no se escribe en el log.
/// </summary>
public sealed record EstadoCorreo(
    EstadoConexionCorreo Estado,
    string? Codigo = null,
    string? Url = null,
    DateTimeOffset? ExpiraEnUtc = null,
    string? Cuenta = null,
    string? Nombre = null,
    string? Motivo = null)
{
    public static readonly EstadoCorreo SinConfigurar = new(EstadoConexionCorreo.SinConfigurar);
    public static readonly EstadoCorreo Desconectado = new(EstadoConexionCorreo.Desconectado);
}

/// <summary>Un token de acceso a Graph y la cuenta a la que pertenece. Su texto nunca enseña el token.</summary>
public sealed record TokenCorreo(string TokenAcceso, string Cuenta)
{
    public override string ToString() => $"TokenCorreo {{ Cuenta = {Cuenta} }}";
}

/// <summary>Los <c>codigo</c> de los 409 de la conexión del correo.</summary>
public static class CodigosCorreo
{
    /// <summary>Falta <c>Correo:ClientId</c>.</summary>
    public const string SinConfigurar = "CorreoSinConfigurar";

    /// <summary>Sin cuenta conectada o con el permiso caducado: «Conecta tu correo en Ajustes».</summary>
    public const string NoConectado = "CorreoNoConectado";
}

/// <summary>
/// La conexión con la cuenta de Outlook.com (una sola, del PC de Eduardo): el código de dispositivo para conectarla, su
/// estado y el token para enviar. Es un singleton; <see cref="ConexionCorreo"/> es la única implementación, con
/// <c>IdentidadCorreoMsal</c> de verdad o <see cref="IdentidadCorreoFalsa"/> en los tests.
/// </summary>
public interface IConexionCorreo
{
    EstadoCorreo Estado();

    /// <summary>
    /// Empieza a conectar y vuelve en cuanto Microsoft da el código (<see cref="EstadoConexionCorreo.Conectando"/>); el
    /// resto sigue en segundo plano. Si ya estaba conectando, devuelve el mismo código; si ya está conectado, no hace nada.
    /// </summary>
    /// <exception cref="RadarEmpleo.Domain.ReglaNegocioException"><see cref="CodigosCorreo.SinConfigurar"/>.</exception>
    Task<EstadoCorreo> EmpezarAsync(CancellationToken cancelacion);

    /// <summary>Deja de esperar el código, si se estaba esperando.</summary>
    EstadoCorreo Cancelar();

    /// <summary>Quita la cuenta: borra la caché del token y <c>cuenta.json</c>.</summary>
    Task<EstadoCorreo> DesconectarAsync(CancellationToken cancelacion);

    /// <summary>Un token para enviar, sin preguntar nada a Eduardo (lo renueva MSAL si hace falta).</summary>
    /// <exception cref="RadarEmpleo.Domain.ReglaNegocioException">
    /// <see cref="CodigosCorreo.SinConfigurar"/>, <see cref="CodigosCorreo.NoConectado"/> (el estado pasa a
    /// <see cref="EstadoConexionCorreo.Caducado"/> si Microsoft pide iniciar sesión otra vez) o, sin código, Microsoft no
    /// ha contestado.
    /// </exception>
    Task<TokenCorreo> TokenAsync(CancellationToken cancelacion);
}

/// <summary>El código que da Microsoft para el flujo de dispositivo.</summary>
public sealed record CodigoDispositivo(string Codigo, string Url, DateTimeOffset ExpiraEnUtc);

/// <summary>La cuenta conectada: su dirección y su nombre visible (el de <c>GET /me</c>).</summary>
public sealed record CuentaCorreo(string Direccion, string? Nombre);

/// <summary>Un fallo de Microsoft al conectar o al renovar el token. El mensaje se puede enseñar.</summary>
public sealed class ConexionCorreoException(string mensaje) : Exception(mensaje);

/// <summary>
/// Lo que <see cref="ConexionCorreo"/> necesita de Microsoft, sin estado propio de la conexión: así la máquina de
/// estados se prueba con <see cref="IdentidadCorreoFalsa"/> y lo único que habla con Microsoft es
/// <c>IdentidadCorreoMsal</c>.
/// </summary>
public interface IIdentidadCorreo
{
    /// <summary>El flujo de código de dispositivo entero: llama a <paramref name="alTenerCodigo"/> y espera a que Eduardo lo use.</summary>
    /// <exception cref="ConexionCorreoException">No ha salido (código caducado, permiso denegado, sin respuesta…).</exception>
    Task<CuentaCorreo> ConectarAsync(Func<CodigoDispositivo, Task> alTenerCodigo, CancellationToken cancelacion);

    /// <summary>Un token sin preguntar nada, o null si no hay cuenta o Microsoft pide iniciar sesión otra vez.</summary>
    /// <exception cref="ConexionCorreoException">Microsoft no ha contestado.</exception>
    Task<string?> TokenSilenciosoAsync(CancellationToken cancelacion);

    /// <summary>Olvida las cuentas y borra la caché del token.</summary>
    Task QuitarAsync(CancellationToken cancelacion);
}
