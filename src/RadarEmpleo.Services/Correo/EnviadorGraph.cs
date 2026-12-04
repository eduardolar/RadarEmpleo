using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Correo;

/// <summary>
/// El envío de verdad con Microsoft Graph (<c>POST /me/sendMail</c>, apartado 2.3 del plan de la F9): el cuerpo en
/// texto (nunca HTML), un solo destinatario, los PDF en base64, la cabecera <c>X-RadarEmpleo-Envio</c> y
/// <c>saveToSentItems</c>. Una sola petición por una conexión nueva, sin seguir redirecciones ni reintentar: lo que no
/// es seguro que no haya salido queda <see cref="DesenlaceEnvio.Desconocido"/>. En el log, el envío, el código y el
/// <c>request-id</c>; nunca el token, el destino, el cuerpo ni los adjuntos.
/// </summary>
/// <param name="cliente">De <c>IHttpClientFactory</c>, con <see cref="CrearManejador"/>.</param>
/// <param name="tiempoMaximo">Lo que se espera a Graph (<c>Correo:TiempoEnvio</c>).</param>
/// <param name="maximoAdjuntosBytes">Tope de los adjuntos sumados (<c>Correo:MaximoAdjuntosBytes</c>).</param>
public sealed class EnviadorGraph(HttpClient cliente, TimeSpan tiempoMaximo, int maximoAdjuntosBytes, ILogger<EnviadorGraph> log)
    : IEnviadorCorreo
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
    public const string MotivoSinConexion = "No se ha podido llegar a Outlook (sin conexión o sin respuesta). " + NoHaSalido;
    public const string MotivoTiempoAgotado = "Outlook no ha contestado a tiempo " + MiraEnviados;
    public const string MotivoCorte = "Se ha cortado la conexión con Outlook " + MiraEnviados;
    public const string MotivoDestinoNoValido = "La dirección del destinatario no es válida (una sola, sin espacios, comas, puntos y coma ni «< >»). " + NoHaSalido;
    public const string MotivoAsuntoNoValido = "El asunto no puede estar vacío ni llevar saltos de línea o caracteres invisibles. " + NoHaSalido;
    public const string MotivoAdjuntoNoValido = "El nombre de un adjunto no es válido (sin rutas, «..» ni caracteres invisibles). " + NoHaSalido;

    /// <summary>«Outlook pide esperar N min…» (redondeado hacia arriba, al menos 1).</summary>
    public static string MotivoEsperar(TimeSpan espera) => $"Outlook pide esperar {Minutos(espera)} min antes de volver a intentarlo. {NoHaSalido}";

    /// <summary>Graph ha contestado algo que no dice ni que ha salido ni que no.</summary>
    public static string MotivoRespuestaInesperada(int codigo) => $"Outlook ha contestado con un error ({codigo}) {MiraEnviados}";

    /// <summary>Un 503 con <c>Retry-After</c>: Graph (o lo que hay delante) está ocupado, pero puede haberlo entregado.</summary>
    public static string MotivoOcupado(TimeSpan espera) =>
        $"Outlook está ocupado (503) y no se sabe si el correo ha salido: espera {Minutos(espera)} min y míralo en Enviados de Outlook antes de volver a intentarlo.";

    public static string MotivoAdjuntosDemasiadoGrandes(int maximo) =>
        string.Create(CultureInfo.GetCultureInfo("es-ES"), $"Los adjuntos pasan de {maximo / 1024d / 1024d:0.#} MB. {NoHaSalido}");

    private static int Minutos(TimeSpan espera) => Math.Max(1, (int)Math.Ceiling(espera.TotalMinutes));

    /// <summary>
    /// El manejador de las conexiones: sin redirecciones, cookies ni credenciales, y sin guardar conexiones (vida e
    /// inactividad a cero: <c>SocketsHttpHandler</c> no devuelve ninguna al grupo). Así cada envío va por una conexión
    /// nueva y el manejador nunca reintenta por su cuenta un POST que una conexión reutilizada cortó tras mandarlo.
    /// </summary>
    public static SocketsHttpHandler CrearManejador() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        Credentials = null,
        PreAuthenticate = false,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.Zero,
        PooledConnectionIdleTimeout = TimeSpan.Zero
    };

    public async Task<ResultadoEnvioCorreo> EnviarAsync(MensajeCorreo mensaje, string tokenAcceso, CancellationToken cancelacion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenAcceso);
        ResultadoEnvioCorreo resultado;
        if (Validar(mensaje, maximoAdjuntosBytes) is { } motivo)
        {
            resultado = ResultadoEnvioCorreo.Rechazado(motivo);
            log.LogWarning("Envío {EnvioId}: no se manda a Graph ({Motivo}).", mensaje.EnvioId, motivo);
            return resultado;
        }

        var contenido = new ContenidoVigilado(Encoding.UTF8.GetBytes(CuerpoJson(mensaje)));
        using var peticion = new HttpRequestMessage(HttpMethod.Post, UrlEnviar) { Content = contenido };
        peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenAcceso);
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancelacion);
        limite.CancelAfter(tiempoMaximo);
        try
        {
            using var respuesta = await cliente.SendAsync(peticion, HttpCompletionOption.ResponseHeadersRead, limite.Token);
            resultado = Clasificar(respuesta);
        }
        // Sin haber empezado a mandar el cuerpo, Graph no puede haber enviado nada: se puede volver a intentar.
        catch (Exception error) when (!contenido.Empezado
            && (error is HttpRequestException or IOException || (error is OperationCanceledException && !cancelacion.IsCancellationRequested)))
        {
            resultado = ResultadoEnvioCorreo.Rechazado(MotivoSinConexion);
        }
        catch (OperationCanceledException) when (!cancelacion.IsCancellationRequested)
        {
            resultado = ResultadoEnvioCorreo.Desconocido(MotivoTiempoAgotado);
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            resultado = ResultadoEnvioCorreo.Desconocido(MotivoCorte);
        }

        log.LogInformation("Envío {EnvioId} por Graph: {Desenlace} (HTTP {Codigo}, request-id {IdPeticion}).",
            mensaje.EnvioId, resultado.Desenlace, resultado.CodigoHttp, resultado.IdPeticion);
        return resultado;
    }

    /// <summary>
    /// La última barrera antes de Graph (el dominio ya lo ha validado): una sola dirección sin separadores ni invisibles,
    /// asunto de una línea, nombres de adjunto sin rutas y los adjuntos dentro del tope. Null si vale; si no, el motivo.
    /// </summary>
    public static string? Validar(MensajeCorreo mensaje, int maximoAdjuntosBytes)
    {
        var para = mensaje.Para ?? "";
        var arroba = para.IndexOf('@');
        if (para.Length is 0 or > 254 || arroba <= 0 || arroba != para.LastIndexOf('@') || arroba == para.Length - 1
            || para.Any(c => char.IsWhiteSpace(c) || c is ',' or ';' or '<' or '>' or '"' or '(' or ')' or '[' or ']' or ':') || ConInvisibles(para))
            return MotivoDestinoNoValido;
        if (string.IsNullOrWhiteSpace(mensaje.Asunto) || ConInvisibles(mensaje.Asunto)) return MotivoAsuntoNoValido;
        foreach (var adjunto in mensaje.Adjuntos)
            if (string.IsNullOrWhiteSpace(adjunto.Nombre) || adjunto.Nombre.IndexOfAny(['/', '\\']) >= 0 || adjunto.Nombre.Contains("..")
                || ConInvisibles(adjunto.Nombre))
                return MotivoAdjuntoNoValido;
        return mensaje.Adjuntos.Sum(adjunto => (long)adjunto.Contenido.Length) > maximoAdjuntosBytes
            ? MotivoAdjuntosDemasiadoGrandes(maximoAdjuntosBytes)
            : null;
    }

    /// <summary>¿Lleva controles (también saltos y tabuladores), formato (bidi, ancho cero) o invisibles?</summary>
    private static bool ConInvisibles(string texto) => texto.Any(char.IsControl) || Textos.PrimerInvisible(texto) is not null;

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
            // Un 503, aunque traiga Retry-After, puede venir de lo que hay delante de Graph con el correo ya entregado.
            HttpStatusCode.ServiceUnavailable when espera is { } tiempo => ResultadoEnvioCorreo.Desconocido(MotivoOcupado(tiempo), codigo, id),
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

    /// <summary>El JSON de la petición, que apunta si se ha empezado a mandar (antes, Graph no puede haber enviado nada).</summary>
    private sealed class ContenidoVigilado : HttpContent
    {
        private readonly byte[] _bytes;
        private int _empezado;

        public ContenidoVigilado(byte[] bytes)
        {
            _bytes = bytes;
            Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        }

        public bool Empezado => Volatile.Read(ref _empezado) == 1;

        protected override Task SerializeToStreamAsync(Stream destino, TransportContext? contexto) =>
            SerializeToStreamAsync(destino, contexto, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream destino, TransportContext? contexto, CancellationToken cancelacion)
        {
            Interlocked.Exchange(ref _empezado, 1);
            await destino.WriteAsync(_bytes, cancelacion);
        }

        protected override bool TryComputeLength(out long largo)
        {
            largo = _bytes.Length;
            return true;
        }
    }
}
