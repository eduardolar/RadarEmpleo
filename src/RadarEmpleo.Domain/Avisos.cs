using System.Buffers.Text;
using System.Security.Cryptography;

namespace RadarEmpleo.Domain;

/// <summary>
/// La suscripción a los avisos (Web Push, F12) de un móvil vinculado: una por móvil. La da el navegador del móvil
/// (<c>PushSubscription.toJSON()</c>): la dirección del servicio de avisos y sus dos claves. Al desvincular el móvil se borra
/// (lo hace la propia BD, con un disparador sobre <see cref="DispositivoMovil.FechaRevocado"/>).
/// </summary>
public class SuscripcionAviso
{
    public const int LargoEndpoint = 1000;

    /// <summary>La clave pública del móvil (65 bytes) en base64url sin relleno.</summary>
    public const int LargoP256dh = 87;

    /// <summary>El secreto de autenticación (16 bytes) en base64url sin relleno.</summary>
    public const int LargoAuth = 22;

    public int Id { get; set; }
    public int DispositivoMovilId { get; set; }
    public DispositivoMovil? DispositivoMovil { get; set; }
    public string Endpoint { get; set; } = "";
    public string P256dh { get; set; } = "";
    public string Auth { get; set; } = "";
    public DateTime FechaAlta { get; set; }

    /// <summary>El día (de Madrid) del último resumen que ha recibido o que ya no le toca: como mucho uno al día.</summary>
    public DateOnly? UltimoResumen { get; set; }
}

/// <summary>Reglas puras de los avisos: cuándo toca el resumen, su texto (solo números) y qué suscripciones se admiten.</summary>
public static class ReglasAvisos
{
    /// <summary>Desde qué hora de Madrid sale el resumen del día (o al arrancar, si el PC estaba apagado).</summary>
    public static readonly TimeOnly HoraResumen = new(9, 0);

    /// <summary>A partir de qué hora de Madrid ya no sale el resumen de ese día.</summary>
    public static readonly TimeOnly HoraLimite = new(21, 0);

    /// <summary>Los envíos que esperan a Eduardo en el PC (los de «Esperan tu OK»).</summary>
    public static readonly IReadOnlyList<EstadoEnvio> EstadosEsperanTuOk =
        [EstadoEnvio.EsperaTuOk, EstadoEnvio.SinConfirmar, EstadoEnvio.NecesitaTuAyuda];

    /// <summary>
    /// Los servicios de avisos de los navegadores (Chrome, Firefox, Edge y Safari). La API solo manda a estos: la dirección la
    /// pone el móvil, y así no puede hacer que el PC llame a otra máquina.
    /// </summary>
    public static readonly IReadOnlyList<string> ServiciosAvisos =
        ["fcm.googleapis.com", "push.services.mozilla.com", "notify.windows.com", "push.apple.com"];

    public const string MensajeEndpoint = "Este navegador no admite los avisos.";
    public const string MensajeClaves = "La suscripción a los avisos no es válida: vuelve a activarlos.";

    /// <summary>Si a esa hora toca el resumen del día: de las 9:00 a las 21:00 de Madrid.</summary>
    public static bool EnHoraDeResumen(DateTime ahoraUtc)
    {
        var hora = TimeOnly.FromDateTime(Fechas.UtcAMadrid(ahoraUtc));
        return hora >= HoraResumen && hora < HoraLimite;
    }

    /// <summary>
    /// El texto del resumen, solo con números (se ve en la pantalla de bloqueo): «Hoy: 2 recordatorios y 1 seguimiento. 1 envío
    /// espera tu OK en el PC.». Null si no hay nada.
    /// </summary>
    public static string? Texto(int recordatorios, int seguimientos, int envios)
    {
        var hoy = new List<string>();
        if (recordatorios > 0) hoy.Add(Contar(recordatorios, "recordatorio", "recordatorios"));
        if (seguimientos > 0) hoy.Add(Contar(seguimientos, "seguimiento", "seguimientos"));
        var frases = new List<string>();
        if (hoy.Count > 0) frases.Add($"Hoy: {string.Join(" y ", hoy)}.");
        if (envios > 0) frases.Add(envios == 1 ? "1 envío espera tu OK en el PC." : $"{envios} envíos esperan tu OK en el PC.");
        return frases.Count == 0 ? null : string.Join(" ", frases);
    }

    private static string Contar(int n, string uno, string varios) => $"{n} {(n == 1 ? uno : varios)}";

    /// <summary>
    /// La dirección de la suscripción si es HTTPS, sin puerto ni usuario y de uno de los <see cref="ServiciosAvisos"/>; si
    /// no, 400 en <c>endpoint</c>.
    /// </summary>
    public static string ValidarEndpoint(string? endpoint)
    {
        if (endpoint is null || endpoint.Length > SuscripcionAviso.LargoEndpoint
            || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort
            || uri.UserInfo.Length > 0 || uri.HostNameType != UriHostNameType.Dns
            || !ServiciosAvisos.Any(s => uri.Host == s || uri.Host.EndsWith("." + s, StringComparison.Ordinal)))
            throw new ValidacionException(MensajeEndpoint, "endpoint");
        return endpoint;
    }

    /// <summary>
    /// Las dos claves del móvil, en base64url sin relleno: la pública, un punto de P-256 sin comprimir (65 bytes) que esté en
    /// la curva; el secreto, 16 bytes. Si no, 400.
    /// </summary>
    public static (string P256dh, string Auth) ValidarClaves(string? p256dh, string? auth)
    {
        if (Bytes(p256dh, SuscripcionAviso.LargoP256dh) is not { Length: 65 } clave || clave[0] != 4 || !EnP256(clave))
            throw new ValidacionException(MensajeClaves, "keys.p256dh");
        if (Bytes(auth, SuscripcionAviso.LargoAuth) is not { Length: 16 })
            throw new ValidacionException(MensajeClaves, "keys.auth");
        return (p256dh!, auth!);
    }

    /// <summary>Si el punto sin comprimir (0x04, X e Y) está en P-256: si no, el cifrado del aviso fallaría al mandarlo.</summary>
    private static bool EnP256(byte[] punto)
    {
        try
        {
            using var clave = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = punto[1..33], Y = punto[33..] }
            });
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static byte[]? Bytes(string? texto, int largo) =>
        texto is not null && texto.Length == largo && texto.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? Base64Url.DecodeFromChars(texto)
            : null;
}
