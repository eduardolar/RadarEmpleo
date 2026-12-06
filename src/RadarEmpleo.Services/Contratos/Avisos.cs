namespace RadarEmpleo.Services.Contratos;

/// <summary>
/// «Avisos en este móvil»: lo que da el navegador al suscribirse (<c>PushSubscription.toJSON()</c>; lo demás, como
/// <c>expirationTime</c>, se ignora). Sin la dirección ni las claves en <see cref="ToString"/>: MVC escribe los argumentos
/// de la acción en el log (en Trace).
/// </summary>
public sealed record SuscribirAvisosRequest(string? Endpoint, ClavesAvisoRequest? Keys)
{
    /// <summary>Lo más que puede ocupar el cuerpo: lo que pase de aquí da 413 sin leerse.</summary>
    public const int TamanoMaximo = 4096;

    public override string ToString() => $"{nameof(SuscribirAvisosRequest)} {{ *** }}";
}

/// <summary>Las dos claves de la suscripción, en base64url.</summary>
public sealed record ClavesAvisoRequest(string? P256dh, string? Auth)
{
    public override string ToString() => $"{nameof(ClavesAvisoRequest)} {{ *** }}";
}

/// <summary>La clave pública VAPID del PC (base64url), la <c>applicationServerKey</c> con la que se suscribe el móvil.</summary>
public sealed record ClaveAvisosDto(string ClavePublica);
