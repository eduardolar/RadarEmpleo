namespace RadarEmpleo.Domain;

/// <summary>
/// Demasiados intentos fallidos seguidos (los del código del QR, <see cref="LimiteCanjear"/>): la API contesta 429 con
/// <c>Retry-After</c> y el mensaje en español en <c>detail</c>.
/// </summary>
public sealed class DemasiadosIntentosException(string mensaje, TimeSpan espera) : InvalidOperationException(mensaje)
{
    /// <summary>Lo que falta para poder volver a intentarlo.</summary>
    public TimeSpan Espera { get; } = espera;
}
