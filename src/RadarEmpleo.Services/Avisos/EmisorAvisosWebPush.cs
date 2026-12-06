using System.Net;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.Extensions.Logging;

namespace RadarEmpleo.Services.Avisos;

/// <summary>
/// Los avisos de verdad: Web Push (RFC 8030) con el contenido cifrado de punta a punta (aes128gcm, RFC 8291) y firmado con
/// VAPID (RFC 8292), con <c>Lib.Net.Http.WebPush</c> (MIT). Sin reintentos propios de la librería: los hace
/// <see cref="AvisosService"/>.
/// </summary>
/// <param name="cliente">De <c>IHttpClientFactory</c>: sin redirecciones, cookies ni credenciales.</param>
public sealed class EmisorAvisosWebPush(HttpClient cliente, ClavesVapid claves, OpcionesAvisos opciones, ILogger<EmisorAvisosWebPush> log)
    : IEmisorAvisos
{
    public string ClavePublica() => claves.Obtener().Publica;

    public async Task<ResultadoAviso> EnviarAsync(DestinoAviso destino, string contenido, TimeSpan vigencia, CancellationToken cancelacion)
    {
        var (publica, privada) = claves.Obtener();
        using var vapid = new VapidAuthentication(publica, privada);
        if (!string.IsNullOrWhiteSpace(opciones.Contacto)) vapid.Subject = opciones.Contacto;
        var suscripcion = new PushSubscription { Endpoint = destino.Endpoint };
        suscripcion.SetKey(PushEncryptionKeyName.P256DH, destino.P256dh);
        suscripcion.SetKey(PushEncryptionKeyName.Auth, destino.Auth);
        var mensaje = new PushMessage(contenido) { TimeToLive = (int)vigencia.TotalSeconds, Urgency = PushMessageUrgency.Normal };
        var servicio = new PushServiceClient(cliente) { AutoRetryAfter = false };
        try
        {
            await servicio.RequestPushMessageDeliveryAsync(suscripcion, mensaje, vapid, VapidAuthenticationScheme.Vapid, cancelacion);
            return ResultadoAviso.Entregado;
        }
        catch (PushServiceClientException e) when (e.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            return ResultadoAviso.Caducada;
        }
        catch (PushServiceClientException e)
        {
            // Sin la dirección (identifica al móvil) ni el cuerpo de la respuesta.
            log.LogWarning("El servicio de avisos ha rechazado el aviso ({Estado}).", (int)e.StatusCode);
            return ResultadoAviso.Fallo;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancelacion.IsCancellationRequested)
        {
            log.LogWarning("No se ha podido mandar el aviso: el servicio de avisos no contesta ({Tipo}).", e.GetType().Name);
            return ResultadoAviso.Fallo;
        }
    }
}
