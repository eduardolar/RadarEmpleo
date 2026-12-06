using System.Security.Cryptography;
using System.Text;

namespace RadarEmpleo.Domain;

/// <summary>
/// Un móvil vinculado (F12): entra por el endpoint «Remoto» con su código en la cabecera <c>X-Radar-Token</c>. Del código
/// solo se guarda el SHA-256 (<see cref="ReglasMovil.Hash"/>), nunca el código. Desvincularlo pone
/// <see cref="FechaRevocado"/> y deja de valer al momento.
/// </summary>
public class DispositivoMovil
{
    public const int LargoNombre = 60;

    /// <summary>SHA-256 en hexadecimal.</summary>
    public const int LargoHash = 64;

    public int Id { get; set; }
    public string Nombre { get; set; } = "";
    public string HashToken { get; set; } = "";
    public DateTime FechaAlta { get; set; }

    /// <summary>La última petición con su código, apuntada como mucho una vez por minuto (<see cref="ReglasMovil.TocaApuntarUso"/>).</summary>
    public DateTime? UltimoUso { get; set; }

    public DateTime? FechaRevocado { get; set; }
}

/// <summary>Reglas puras de la vinculación de los móviles: nombres, secretos, caducidad del código del QR y dirección remota.</summary>
public static class ReglasMovil
{
    /// <summary>Lo que vale el código de un solo uso del QR.</summary>
    public static readonly TimeSpan VigenciaCodigo = TimeSpan.FromMinutes(10);

    /// <summary>Cada cuánto se apunta, como mucho, el último uso de un móvil (para no escribir en la BD en cada petición).</summary>
    public static readonly TimeSpan IntervaloUltimoUso = TimeSpan.FromMinutes(1);

    /// <summary>Bytes aleatorios del código del QR y del token: en base64url sin relleno, <see cref="LargoSecreto"/> caracteres.</summary>
    public const int BytesSecreto = 32;

    public const int LargoSecreto = 43;

    public const string MensajeNombreVacio = "Ponle un nombre al móvil.";
    public const string MensajeNombreLargo = "El nombre del móvil no puede tener más de 60 caracteres.";

    /// <summary>El nombre sin espacios a los lados ni caracteres invisibles; 400 si se queda vacío o pasa de 60.</summary>
    public static string NormalizarNombre(string? nombre)
    {
        var limpio = Textos.QuitarInvisibles(nombre ?? "").Trim();
        if (limpio.Length == 0) throw new ValidacionException(MensajeNombreVacio, "nombre");
        if (limpio.Length > DispositivoMovil.LargoNombre) throw new ValidacionException(MensajeNombreLargo, "nombre");
        return limpio;
    }

    /// <summary>SHA-256 del secreto en hexadecimal en minúsculas: lo único que se guarda de un código o de un token.</summary>
    public static string Hash(string secreto) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secreto)));

    /// <summary>
    /// Si tiene la forma de un secreto de la app (<see cref="LargoSecreto"/> caracteres de base64url). Lo demás se rechaza
    /// sin calcular nada ni ir a la BD.
    /// </summary>
    public static bool FormatoValido(string? secreto) =>
        secreto is { Length: LargoSecreto } && secreto.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Si toca apuntar el último uso: nunca se ha apuntado o hace un minuto o más.</summary>
    public static bool TocaApuntarUso(DateTime? ultimoUso, DateTime ahoraUtc) =>
        ultimoUso is not { } antes || ahoraUtc - antes >= IntervaloUltimoUso;

    /// <summary>
    /// La dirección del PC en la tailnet (<c>Movil:DireccionRemota</c>, p. ej. «radar-pc.tail0000.ts.net») en minúsculas,
    /// o null si está vacía o no es un nombre de máquina (con esquema, puerto, ruta o comodín no vale).
    /// </summary>
    public static string? DireccionValida(string? direccion)
    {
        var limpia = direccion?.Trim().ToLowerInvariant();
        return !string.IsNullOrEmpty(limpia) && limpia.Contains('.') && Uri.CheckHostName(limpia) == UriHostNameType.Dns ? limpia : null;
    }
}

/// <summary>
/// Los canjes fallidos del código del QR (F12): como mucho <see cref="PorMinuto"/> en una ventana de un minuto que empieza
/// con el primer fallo, para todos los móviles a la vez (detrás de <c>tailscale serve</c> todo llega desde 127.0.0.1). Solo
/// cuentan los códigos con la forma de un secreto de la app que no valen: una petición mal formada no gasta intentos. Al
/// llegar al máximo, lo que no vale da 429 hasta que acabe la ventana; el código bueno y vigente no pasa por aquí (quien lo
/// usa lo comprueba antes), así que nadie puede impedir vincular. No es seguro entre hilos: quien lo guarda lo usa con su
/// cerrojo.
/// </summary>
public sealed class LimiteCanjear
{
    /// <summary>Canjes fallidos por minuto, entre todos los móviles.</summary>
    public const int PorMinuto = 5;

    public static readonly TimeSpan Ventana = TimeSpan.FromMinutes(1);

    private DateTime _inicio;
    private int _fallos;
    private bool _rechazado;

    /// <summary>Un canje rechazado: lo que falta para poder volver a intentarlo y si es el primer rechazo de la ventana.</summary>
    public readonly record struct Rechazo(TimeSpan Espera, bool Primero);

    /// <summary>Lo que falta para poder volver a intentarlo, o null si se puede ya. Solo pregunta: no apunta nada.</summary>
    public TimeSpan? Espera(DateTime ahoraUtc)
    {
        Renovar(ahoraUtc);
        return _fallos >= PorMinuto ? _inicio + Ventana - ahoraUtc : null;
    }

    /// <summary>
    /// Antes de cada canje: null si se puede intentar; si no, el <see cref="Rechazo"/>, que dice si es el primero de la
    /// ventana (para avisar en el log una sola vez por bloqueo).
    /// </summary>
    public Rechazo? Comprobar(DateTime ahoraUtc)
    {
        if (Espera(ahoraUtc) is not { } espera) return null;
        var primero = !_rechazado;
        _rechazado = true;
        return new Rechazo(espera, primero);
    }

    /// <summary>Apunta un canje fallido; el primero de la ventana la empieza.</summary>
    public void ApuntarFallo(DateTime ahoraUtc)
    {
        Renovar(ahoraUtc);
        if (_fallos == 0) _inicio = ahoraUtc;
        _fallos++;
    }

    /// <summary>
    /// Pasada la ventana, los fallos dejan de contar; también si el reloj vuelve atrás más de una ventana (un cambio de hora
    /// del sistema). Un retroceso menor no la reinicia: dos peticiones que leen la hora casi a la vez no pueden vaciarla.
    /// </summary>
    private void Renovar(DateTime ahoraUtc)
    {
        var transcurrido = ahoraUtc - _inicio;
        if (transcurrido < Ventana && transcurrido > -Ventana) return;
        _fallos = 0;
        _rechazado = false;
    }
}
