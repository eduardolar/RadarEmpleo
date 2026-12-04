using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace RadarEmpleo.Services.Correo;

/// <summary>
/// El envío de verdad con Microsoft Graph (<c>POST /me/sendMail</c>, apartado 2.3 del plan de la F9): el cuerpo en
/// texto (nunca HTML), un solo destinatario, los PDF en base64, la cabecera <c>X-RadarEmpleo-Envio</c> y
/// <c>saveToSentItems</c>. Una sola petición, sin seguir redirecciones ni reintentar: lo que no es seguro que no haya
/// salido queda <see cref="DesenlaceEnvio.Desconocido"/>. En el log, el envío, el código y el <c>request-id</c>; nunca
/// el token, el destino, el cuerpo ni los adjuntos.
/// </summary>
/// <param name="cliente">De <c>IHttpClientFactory</c>, con <see cref="CrearManejador"/>.</param>
/// <param name="tiempoMaximo">Lo que se espera a Graph (<c>Correo:TiempoEnvio</c>).</param>
public sealed class EnviadorGraph(HttpClient cliente, TimeSpan tiempoMaximo, ILogger<EnviadorGraph> log) : IEnviadorCorreo
{
    public const string UrlEnviar = "https://graph.microsoft.com/v1.0/me/sendMail";
    public const string CabeceraEnvio = "X-RadarEmpleo-Envio";

    private const string NoHaSalido = "El correo no ha salido.";
    private const string MiraEnviados = "y no se sabe si el correo ha salido: míralo en Enviados de Outlook antes de volver a intentarlo.";

    public const string MotivoDatosNoValidos = "Outlook ha rechazado el correo por datos no válidos (revisa la dirección del destinatario). " + NoHaSalido;
    public const string MotivoCaducado = "El permiso para usar tu correo ha caducado: vuelve a conectarlo en Ajustes. " + NoHaSalido;
    public const string MotivoProhibido = "Outlook no deja enviar este correo desde tu cuenta (permiso denegado o cuenta bloqueada). " + NoHaSalido;
    public const string MotivoSinBuzon = "Outlook no encuentra tu buzón. " + NoHaSalido;
    public const string MotivoDemasiadoGrande = "Los adjuntos son demasiado grandes para Outlook. " + NoHaSalido;
    public const string MotivoFormato = "Outlook no ha aceptado el formato del correo. " + NoHaSalido;
    public const string MotivoEsperarUnRato = "Outlook pide esperar un rato antes de volver a intentarlo. " + NoHaSalido;
    public const string MotivoSinConexion = "No se ha podido llegar a Outlook (sin conexión). " + NoHaSalido;
    public const string MotivoTiempoAgotado = "Outlook no ha contestado a tiempo " + MiraEnviados;
    public const string MotivoCorte = "Se ha cortado la conexión con Outlook " + MiraEnviados;

    /// <summary>«Outlook pide esperar N min…» (redondeado hacia arriba, al menos 1).</summary>
    public static string MotivoEsperar(TimeSpan espera) =>
        $"Outlook pide esperar {Math.Max(1, (int)Math.Ceiling(espera.TotalMinutes))} min antes de volver a intentarlo. {NoHaSalido}";

    /// <summary>Graph ha contestado algo que no dice ni que ha salido ni que no.</summary>
    public static string MotivoRespuestaInesperada(int codigo) => $"Outlook ha contestado con un error ({codigo}) {MiraEnviados}";

    /// <summary>El manejador de las conexiones: sin redirecciones, cookies ni credenciales.</summary>
    public static SocketsHttpHandler CrearManejador() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        Credentials = null,
        PreAuthenticate = false,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    };

    public async Task<ResultadoEnvioCorreo> EnviarAsync(MensajeCorreo mensaje, string tokenAcceso, CancellationToken cancelacion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenAcceso);
        ArgumentException.ThrowIfNullOrWhiteSpace(mensaje.Para);
        using var peticion = new HttpRequestMessage(HttpMethod.Post, UrlEnviar)
        {
            Content = new StringContent(CuerpoJson(mensaje), Encoding.UTF8, "application/json")
        };
        peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenAcceso);
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancelacion);
        limite.CancelAfter(tiempoMaximo);

        ResultadoEnvioCorreo resultado;
        try
        {
            using var respuesta = await cliente.SendAsync(peticion, HttpCompletionOption.ResponseHeadersRead, limite.Token);
            resultado = Clasificar(respuesta);
        }
        catch (OperationCanceledException) when (!cancelacion.IsCancellationRequested)
        {
            resultado = ResultadoEnvioCorreo.Desconocido(MotivoTiempoAgotado);
        }
        // Sin llegar a conectar (ni nombre, ni conexión, ni TLS): la petición no ha salido del PC.
        catch (HttpRequestException error) when (error.HttpRequestError is HttpRequestError.NameResolutionError
            or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError)
        {
            resultado = ResultadoEnvioCorreo.Rechazado(MotivoSinConexion);
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            resultado = ResultadoEnvioCorreo.Desconocido(MotivoCorte);
        }

        log.LogInformation("Envío {EnvioId} por Graph: {Desenlace} (HTTP {Codigo}, request-id {IdPeticion}).",
            mensaje.EnvioId, resultado.Desenlace, resultado.CodigoHttp, resultado.IdPeticion);
        return resultado;
    }

    /// <summary>Lo que dice la respuesta de Graph: solo 202 es «enviado»; solo los rechazos seguros son «no ha salido».</summary>
    public static ResultadoEnvioCorreo Clasificar(HttpResponseMessage respuesta)
    {
        var codigo = (int)respuesta.StatusCode;
        var id = respuesta.Headers.TryGetValues("request-id", out var valores) ? valores.FirstOrDefault() : null;
        var espera = respuesta.Headers.RetryAfter?.Delta;
        ResultadoEnvioCorreo Rechazado(string motivo, bool reconectar = false) => ResultadoEnvioCorreo.Rechazado(motivo, reconectar, codigo, id);

        return respuesta.StatusCode switch
        {
            HttpStatusCode.Accepted => ResultadoEnvioCorreo.Aceptado(codigo, id),
            HttpStatusCode.BadRequest => Rechazado(MotivoDatosNoValidos),
            HttpStatusCode.Unauthorized => Rechazado(MotivoCaducado, reconectar: true),
            HttpStatusCode.Forbidden => Rechazado(MotivoProhibido),
            HttpStatusCode.NotFound => Rechazado(MotivoSinBuzon),
            HttpStatusCode.RequestEntityTooLarge => Rechazado(MotivoDemasiadoGrande),
            HttpStatusCode.UnsupportedMediaType => Rechazado(MotivoFormato),
            HttpStatusCode.TooManyRequests => Rechazado(espera is { } tiempo ? MotivoEsperar(tiempo) : MotivoEsperarUnRato),
            // Un 503 con Retry-After es Graph diciendo «ahora no»; sin él, puede haber pasado cualquier cosa.
            HttpStatusCode.ServiceUnavailable when espera is { } tiempo => Rechazado(MotivoEsperar(tiempo)),
            _ => ResultadoEnvioCorreo.Desconocido(MotivoRespuestaInesperada(codigo), codigo, id)
        };
    }

    /// <summary>El JSON de <c>sendMail</c>: texto plano, un destinatario y nada más que lo que hay en el mensaje.</summary>
    public static string CuerpoJson(MensajeCorreo mensaje) => new JsonObject
    {
        ["message"] = new JsonObject
        {
            ["subject"] = mensaje.Asunto,
            ["body"] = new JsonObject { ["contentType"] = "Text", ["content"] = mensaje.Cuerpo },
            ["toRecipients"] = new JsonArray(new JsonObject { ["emailAddress"] = new JsonObject { ["address"] = mensaje.Para } }),
            ["attachments"] = new JsonArray([.. mensaje.Adjuntos.Select(adjunto => new JsonObject
            {
                ["@odata.type"] = "#microsoft.graph.fileAttachment",
                ["name"] = adjunto.Nombre,
                ["contentType"] = "application/pdf",
                ["contentBytes"] = Convert.ToBase64String(adjunto.Contenido)
            })]),
            ["internetMessageHeaders"] = new JsonArray(new JsonObject
            {
                ["name"] = CabeceraEnvio,
                ["value"] = mensaje.EnvioId.ToString(CultureInfo.InvariantCulture)
            })
        },
        ["saveToSentItems"] = true
    }.ToJsonString();
}
