using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="EnviadorGraph"/> con un <see cref="HttpMessageHandler"/> falso: nunca se manda un correo de verdad ni se
/// llama a Microsoft. Y <see cref="EnviadorCorreoFalso"/>.
/// </summary>
public sealed class EnviadorGraphTests
{
    private const string Token = "eyJ0b2tlbi1kZS1wcnVlYmEi";

    private static readonly MensajeCorreo Mensaje = new(42, "rrhh@empresa-ejemplo.es", "Candidatura: Analista – Persona Ejemplo",
        "Hola:\n\nAdjunto mi CV.\n\nUn saludo,\nPersona Ejemplo",
        [new AdjuntoCorreo("CV_Persona_Ejemplo.pdf", Encoding.ASCII.GetBytes("%PDF-1.4 cv")), new AdjuntoCorreo("Carta.pdf", [0x25, 0x50, 0x44, 0x46, 0xFF])]);

    private readonly ManejadorFalso _graph = new();
    private string? _cuerpoEnviado;

    private EnviadorGraph Enviador(TimeSpan? tiempo = null) =>
        new(new HttpClient(_graph), tiempo ?? TimeSpan.FromSeconds(60), NullLogger<EnviadorGraph>.Instance);

    /// <summary>Graph contesta <paramref name="respuesta"/> y se guarda el cuerpo que se le ha mandado.</summary>
    private void Contesta(Func<HttpResponseMessage> respuesta) =>
        _graph.Responder(async (peticion, cancelacion) =>
        {
            _cuerpoEnviado = await peticion.Content!.ReadAsStringAsync(cancelacion);
            return respuesta();
        });

    private static HttpResponseMessage Respuesta(int codigo, TimeSpan? reintentarEn = null)
    {
        var respuesta = new HttpResponseMessage((HttpStatusCode)codigo) { Content = new StringContent("""{"error":{"code":"X","message":"en inglés"}}""") };
        respuesta.Headers.Add("request-id", "id-de-graph");
        if (reintentarEn is { } tiempo) respuesta.Headers.RetryAfter = new RetryConditionHeaderValue(tiempo);
        return respuesta;
    }

    private async Task<ResultadoEnvioCorreo> EnviarUnaVez(EnviadorGraph? enviador = null)
    {
        var resultado = await (enviador ?? Enviador()).EnviarAsync(Mensaje, Token, CancellationToken.None);
        Assert.Single(_graph.Peticiones);
        return resultado;
    }

    [Fact]
    public async Task Enviar_Con202_EsAceptadoYMandaElJsonExactoEnTextoConUnDestinatario()
    {
        Contesta(() => Respuesta(202));

        Assert.Equal(ResultadoEnvioCorreo.Aceptado(202, "id-de-graph"), await EnviarUnaVez());

        var peticion = Assert.Single(_graph.Peticiones);
        Assert.Equal((HttpMethod.Post, "https://graph.microsoft.com/v1.0/me/sendMail", $"Bearer {Token}", "application/json"),
            (peticion.Method, peticion.RequestUri!.OriginalString, peticion.Headers.Authorization!.ToString(), peticion.Content!.Headers.ContentType!.MediaType));
        var esperado = """
            {"message":{
              "subject":"Candidatura: Analista – Persona Ejemplo",
              "body":{"contentType":"Text","content":"Hola:\n\nAdjunto mi CV.\n\nUn saludo,\nPersona Ejemplo"},
              "toRecipients":[{"emailAddress":{"address":"rrhh@empresa-ejemplo.es"}}],
              "attachments":[
                {"@odata.type":"#microsoft.graph.fileAttachment","name":"CV_Persona_Ejemplo.pdf","contentType":"application/pdf","contentBytes":"JVBERi0xLjQgY3Y="},
                {"@odata.type":"#microsoft.graph.fileAttachment","name":"Carta.pdf","contentType":"application/pdf","contentBytes":"JVBERv8="}],
              "internetMessageHeaders":[{"name":"X-RadarEmpleo-Envio","value":"42"}]},
             "saveToSentItems":true}
            """;
        Assert.Equal(JsonNode.Parse(esperado)!.ToJsonString(), _cuerpoEnviado);
    }

    [Theory]
    [InlineData(400, EnviadorGraph.MotivoDatosNoValidos)]
    [InlineData(403, EnviadorGraph.MotivoProhibido)]
    [InlineData(404, EnviadorGraph.MotivoSinBuzon)]
    [InlineData(413, EnviadorGraph.MotivoDemasiadoGrande)]
    [InlineData(415, EnviadorGraph.MotivoFormato)]
    [InlineData(429, EnviadorGraph.MotivoEsperarUnRato)]
    public async Task Enviar_ConUnRechazoSeguro_EsRechazadoConSuMotivoSinReintentar(int codigo, string motivo)
    {
        Contesta(() => Respuesta(codigo));

        Assert.Equal(ResultadoEnvioCorreo.Rechazado(motivo, false, codigo, "id-de-graph"), await EnviarUnaVez());
    }

    [Fact]
    public async Task Enviar_Con401_EsRechazadoYPideReconectar()
    {
        Contesta(() => Respuesta(401));

        Assert.Equal(ResultadoEnvioCorreo.Rechazado(EnviadorGraph.MotivoCaducado, true, 401, "id-de-graph"), await EnviarUnaVez());
        Assert.Equal("El permiso para usar tu correo ha caducado: vuelve a conectarlo en Ajustes. El correo no ha salido.", EnviadorGraph.MotivoCaducado);
    }

    [Theory]
    [InlineData(429, 90, "Outlook pide esperar 2 min antes de volver a intentarlo. El correo no ha salido.")]
    [InlineData(503, 30, "Outlook pide esperar 1 min antes de volver a intentarlo. El correo no ha salido.")]
    [InlineData(503, 0, "Outlook pide esperar 1 min antes de volver a intentarlo. El correo no ha salido.")]
    public async Task Enviar_ConRetryAfter_EsRechazadoYDiceCuantoEsperar(int codigo, int segundos, string motivo)
    {
        Contesta(() => Respuesta(codigo, TimeSpan.FromSeconds(segundos)));

        Assert.Equal(ResultadoEnvioCorreo.Rechazado(motivo, false, codigo, "id-de-graph"), await EnviarUnaVez());
    }

    [Theory]
    [InlineData(200)]
    [InlineData(302)]
    [InlineData(409)]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public async Task Enviar_ConCualquierOtraRespuesta_EsDesconocidoSinSeguirRedireccionesNiReintentar(int codigo)
    {
        Contesta(() =>
        {
            var respuesta = Respuesta(codigo);
            if (codigo == 302) respuesta.Headers.Location = new Uri("https://graph.microsoft.com/v1.0/me/sendMail");
            return respuesta;
        });

        var resultado = await EnviarUnaVez();

        Assert.Equal(ResultadoEnvioCorreo.Desconocido(EnviadorGraph.MotivoRespuestaInesperada(codigo), codigo, "id-de-graph"), resultado);
        Assert.Equal($"Outlook ha contestado con un error ({codigo}) y no se sabe si el correo ha salido: míralo en Enviados de Outlook antes de volver a intentarlo.",
            resultado.Motivo);
    }

    [Theory]
    [InlineData(HttpRequestError.NameResolutionError, DesenlaceEnvio.Rechazado, EnviadorGraph.MotivoSinConexion)]
    [InlineData(HttpRequestError.ConnectionError, DesenlaceEnvio.Rechazado, EnviadorGraph.MotivoSinConexion)]
    [InlineData(HttpRequestError.SecureConnectionError, DesenlaceEnvio.Rechazado, EnviadorGraph.MotivoSinConexion)]
    [InlineData(HttpRequestError.ResponseEnded, DesenlaceEnvio.Desconocido, EnviadorGraph.MotivoCorte)]
    [InlineData(HttpRequestError.InvalidResponse, DesenlaceEnvio.Desconocido, EnviadorGraph.MotivoCorte)]
    [InlineData(HttpRequestError.Unknown, DesenlaceEnvio.Desconocido, EnviadorGraph.MotivoCorte)]
    public async Task Enviar_ConUnFalloDeRed_SoloEsRechazadoSiNoLlegoAConectar(HttpRequestError error, DesenlaceEnvio desenlace, string motivo)
    {
        _graph.Responder((_, _) => throw new HttpRequestException(error, "fallo simulado"));

        Assert.Equal(new ResultadoEnvioCorreo(desenlace, motivo), await EnviarUnaVez());
    }

    [Fact]
    public async Task Enviar_SiSeCortaLeyendo_EsDesconocido()
    {
        _graph.Responder((_, _) => throw new IOException("conexión cerrada por el otro lado"));

        Assert.Equal(ResultadoEnvioCorreo.Desconocido(EnviadorGraph.MotivoCorte), await EnviarUnaVez());
    }

    [Fact]
    public async Task Enviar_SiGraphNoContestaATiempo_EsDesconocido()
    {
        _graph.Responder(async (_, cancelacion) =>
        {
            await Task.Delay(Timeout.Infinite, cancelacion);
            throw new InvalidOperationException("No debería llegar aquí.");
        });

        var resultado = await EnviarUnaVez(Enviador(TimeSpan.FromMilliseconds(50)));

        Assert.Equal(ResultadoEnvioCorreo.Desconocido(EnviadorGraph.MotivoTiempoAgotado), resultado);
        Assert.Equal("Outlook no ha contestado a tiempo y no se sabe si el correo ha salido: míralo en Enviados de Outlook antes de volver a intentarlo.",
            resultado.Motivo);
    }

    [Fact]
    public async Task Enviar_CanceladoPorQuienLlama_LanzaLaCancelacion()
    {
        _graph.Responder(async (_, cancelacion) =>
        {
            await Task.Delay(Timeout.Infinite, cancelacion);
            throw new InvalidOperationException("No debería llegar aquí.");
        });
        using var cancelar = new CancellationTokenSource();

        var envio = Enviador().EnviarAsync(Mensaje, Token, cancelar.Token);
        await Esperar.HastaAsync(() => _graph.Peticiones.Count == 1, "La petición no ha llegado a Graph.");
        await cancelar.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => envio);
    }

    [Theory]
    [InlineData("", "rrhh@empresa-ejemplo.es")]
    [InlineData(" ", "rrhh@empresa-ejemplo.es")]
    [InlineData(Token, "")]
    public async Task Enviar_SinTokenOSinDestino_NoPideNada(string token, string para)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Enviador().EnviarAsync(Mensaje with { Para = para }, token, CancellationToken.None));

        Assert.Empty(_graph.Peticiones);
    }

    [Fact]
    public void Manejador_NoSigueRedireccionesNiGuardaCookiesNiCredenciales()
    {
        using var manejador = EnviadorGraph.CrearManejador();

        Assert.Equal((false, false, false), (manejador.AllowAutoRedirect, manejador.UseCookies, manejador.PreAuthenticate));
        Assert.Null(manejador.Credentials);
    }

    [Fact]
    public void Mensaje_SuTextoNoEnsenaElDestinoNiElCuerpo() =>
        Assert.Equal("MensajeCorreo { EnvioId = 42, Adjuntos = 2 }", Mensaje.ToString());

    [Fact]
    public async Task Falso_ApuntaElMensajeYElTokenYContestaLoProgramadoCuandoSeSueltaLaBarrera()
    {
        var barrera = new TaskCompletionSource();
        var falso = new EnviadorCorreoFalso { Barrera = barrera.Task, Resultado = ResultadoEnvioCorreo.Desconocido("no se sabe") };

        var envio = falso.EnviarAsync(Mensaje, Token, CancellationToken.None);

        Assert.False(envio.IsCompleted);
        Assert.Equal([Mensaje], falso.Mensajes);
        Assert.Equal([Token], falso.Tokens);
        barrera.SetResult();
        Assert.Equal(ResultadoEnvioCorreo.Desconocido("no se sabe"), await envio);
        Assert.Equal(ResultadoEnvioCorreo.Aceptado(202), await new EnviadorCorreoFalso().EnviarAsync(Mensaje, Token, CancellationToken.None));
    }
}
