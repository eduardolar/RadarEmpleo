using System.Collections.Concurrent;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Avisos;

/// <summary>Adónde va un aviso: la suscripción del móvil, tal como la dio su navegador.</summary>
public sealed record DestinoAviso(string Endpoint, string P256dh, string Auth)
{
    public override string ToString() => $"{nameof(DestinoAviso)} {{ *** }}";
}

/// <summary>Qué ha pasado con un aviso.</summary>
public enum ResultadoAviso
{
    /// <summary>El servicio de avisos lo ha aceptado.</summary>
    Entregado,

    /// <summary>La suscripción ya no existe (404 o 410): se borra.</summary>
    Caducada,

    /// <summary>No ha salido (sin red, el servicio no contesta o lo rechaza): se reintenta más tarde.</summary>
    Fallo
}

/// <summary>Manda los avisos al móvil (Web Push con VAPID) o, en los tests, hace como que los manda.</summary>
public interface IEmisorAvisos
{
    /// <summary>La clave pública VAPID en base64url (la genera la primera vez). 409 si los avisos no funcionan aquí.</summary>
    string ClavePublica();

    /// <summary>Manda <paramref name="contenido"/> (JSON) cifrado al móvil; si no lo ha recibido en <paramref name="vigencia"/>, se pierde.</summary>
    Task<ResultadoAviso> EnviarAsync(DestinoAviso destino, string contenido, TimeSpan vigencia, CancellationToken cancelacion);
}

/// <summary>Los textos y códigos de los avisos que salen en la API.</summary>
public static class MensajesAvisos
{
    public const string NoDisponibles = "Los avisos no funcionan en este PC.";
    public const string CodigoNoDisponibles = "AvisosNoDisponibles";
    public const string SoloMovil = "Los avisos se activan desde el móvil, en Ajustes.";
    public const string MovilDesvinculado = "Este móvil ya no está vinculado. Vincúlalo otra vez desde Ajustes, en el PC.";
}

/// <summary>
/// Emisor sin red, para los tests y las pruebas con <c>Avisos:Proveedor=Falso</c>: apunta cada aviso y contesta
/// <see cref="Resultado"/>.
/// </summary>
public sealed class EmisorAvisosFalso : IEmisorAvisos
{
    /// <summary>Una clave pública de mentira con la forma de la de verdad (un punto de P-256 sin comprimir, en base64url).</summary>
    public const string ClaveDePrueba = "BAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private readonly ConcurrentQueue<(DestinoAviso Destino, string Contenido)> _avisos = new();

    /// <summary>Lo que contesta (por defecto, entregado).</summary>
    public ResultadoAviso Resultado { get; set; } = ResultadoAviso.Entregado;

    /// <summary>Los avisos que se le han pedido mandar, en orden.</summary>
    public IReadOnlyList<(DestinoAviso Destino, string Contenido)> Avisos => [.. _avisos];

    public string ClavePublica() => ClaveDePrueba;

    public Task<ResultadoAviso> EnviarAsync(DestinoAviso destino, string contenido, TimeSpan vigencia, CancellationToken cancelacion)
    {
        cancelacion.ThrowIfCancellationRequested();
        _avisos.Enqueue((destino, contenido));
        return Task.FromResult(Resultado);
    }
}

/// <summary>El emisor de la demo: no manda nada ni tiene claves.</summary>
public sealed class EmisorAvisosApagado : IEmisorAvisos
{
    public string ClavePublica() => throw new ReglaNegocioException(MensajesAvisos.NoDisponibles, MensajesAvisos.CodigoNoDisponibles);

    public Task<ResultadoAviso> EnviarAsync(DestinoAviso destino, string contenido, TimeSpan vigencia, CancellationToken cancelacion) =>
        Task.FromResult(ResultadoAviso.Fallo);
}
