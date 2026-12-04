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

    private static readonly MensajeCorreo Mensaje = new(42, "rrhh@empresa-ejemplo.example", "Candidatura: Analista – Persona Ejemplo",
        "Hola:\n\nAdjunto mi CV.\n\nUn saludo,\nPersona Ejemplo",
        [new AdjuntoCorreo("CV_Persona_Ejemplo.pdf", Encoding.ASCII.GetBytes("%PDF-1.4 cv")), new AdjuntoCorreo("Carta.pdf", [0x25, 0x50, 0x44, 0x46, 0xFF])]);

    private readonly ManejadorFalso _graph = new();
    private string? _cuerpoEnviado;

    private EnviadorGraph Enviador(TimeSpan? tiempo = null) =>
        new(new HttpClient(_graph), tiempo ?? TimeSpan.FromSeconds(60), Maximo, NullLogger<EnviadorGraph>.Instance);

    private const int Maximo = 2_621_440;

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
              "toRecipients":[{"emailAddress":{"address":"rrhh@empresa-ejemplo.example"}}],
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

    [Fact]
    public async Task Enviar_Con429YRetryAfter_EsRechazadoYDiceCuantoEsperar()
    {
        Contesta(() => Respuesta(429, TimeSpan.FromSeconds(90)));

        Assert.Equal(ResultadoEnvioCorreo.Rechazado("Outlook pide esperar 2 min antes de volver a intentarlo. El correo no ha salido.", false, 429, "id-de-graph"),
            await EnviarUnaVez());
    }

    [Theory]
    [InlineData(30, 1)]
    [InlineData(0, 1)]
    [InlineData(150, 3)]
    public async Task Enviar_Con503YRetryAfter_EsDesconocidoPorqueQuizaYaSalio(int segundos, int minutos)
    {
        Contesta(() => Respuesta(503, TimeSpan.FromSeconds(segundos)));

        Assert.Equal(ResultadoEnvioCorreo.Desconocido(
                $"Outlook está ocupado (503) y no se sabe si el correo ha salido: espera {minutos} min y míralo en Enviados de Outlook antes de volver a intentarlo.",
                503, "id-de-graph"),
            await EnviarUnaVez());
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

    public static TheoryData<Exception> FallosDeRed() => new()
    {
        new HttpRequestException(HttpRequestError.NameResolutionError, "fallo simulado"),
        new HttpRequestException(HttpRequestError.ConnectionError, "fallo simulado"),
        new HttpRequestException(HttpRequestError.SecureConnectionError, "fallo simulado"),
        new HttpRequestException(HttpRequestError.ResponseEnded, "fallo simulado"),
        new HttpRequestException(HttpRequestError.Unknown, "fallo simulado"),
        new IOException("conexión cerrada por el otro lado")
    };

    [Theory]
    [MemberData(nameof(FallosDeRed))]
    public async Task Enviar_ConUnFalloDeRedAntesDeMandarElCuerpo_EsRechazado(Exception fallo)
    {
        _graph.Responder((_, _) => throw fallo);

        Assert.Equal(ResultadoEnvioCorreo.Rechazado(EnviadorGraph.MotivoSinConexion), await EnviarUnaVez());
    }

    [Theory]
    [MemberData(nameof(FallosDeRed))]
    public async Task Enviar_ConUnFalloDeRedTrasEmpezarAMandarElCuerpo_EsDesconocidoAunqueDigaQueNoConecto(Exception fallo)
    {
        _graph.Responder(async (peticion, cancelacion) =>
        {
            await peticion.Content!.ReadAsStringAsync(cancelacion);
            throw fallo;
        });

        Assert.Equal(ResultadoEnvioCorreo.Desconocido(EnviadorGraph.MotivoCorte), await EnviarUnaVez());
    }

    [Fact]
    public async Task Enviar_SiGraphNoContestaATiempoTrasMandarElCuerpo_EsDesconocido()
    {
        _graph.Responder(async (peticion, cancelacion) =>
        {
            await peticion.Content!.ReadAsStringAsync(cancelacion);
            await Task.Delay(Timeout.Infinite, cancelacion);
            throw new InvalidOperationException("No debería llegar aquí.");
        });

        var resultado = await EnviarUnaVez(Enviador(TimeSpan.FromMilliseconds(50)));

        Assert.Equal(ResultadoEnvioCorreo.Desconocido(EnviadorGraph.MotivoTiempoAgotado), resultado);
        Assert.Equal("Outlook no ha contestado a tiempo y no se sabe si el correo ha salido: míralo en Enviados de Outlook antes de volver a intentarlo.",
            resultado.Motivo);
    }

    [Fact]
    public async Task Enviar_SiNoSeLlegaAConectarATiempo_EsRechazado()
    {
        _graph.Responder(async (_, cancelacion) =>
        {
            await Task.Delay(Timeout.Infinite, cancelacion);
            throw new InvalidOperationException("No debería llegar aquí.");
        });

        Assert.Equal(ResultadoEnvioCorreo.Rechazado(EnviadorGraph.MotivoSinConexion), await EnviarUnaVez(Enviador(TimeSpan.FromMilliseconds(50))));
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
    [InlineData("")]
    [InlineData(" ")]
    public async Task Enviar_SinToken_NoPideNada(string token)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Enviador().EnviarAsync(Mensaje, token, CancellationToken.None));

        Assert.Empty(_graph.Peticiones);
    }

    [Theory]
    [InlineData("")]
    [InlineData("sin-arroba.es")]
    [InlineData("@empresa.es")]
    [InlineData("rrhh@")]
    [InlineData("a@b@empresa.example")]
    [InlineData("rrhh@empresa.example, otro@empresa.example")]
    [InlineData("rrhh@empresa.example;otro@empresa.example")]
    [InlineData("Persona <rrhh@empresa.example>")]
    [InlineData("rrhh@empresa.example\r\nBcc:otro@empresa.example")]
    [InlineData("rrhh@empresa\u202E.es")]
    [InlineData("rrhh\u200B@empresa.example")]
    [InlineData("\"rrhh\"@empresa.es")]
    public async Task Enviar_ConUnDestinoNoValido_EsRechazadoSinPedirNada(string para)
    {
        var resultado = await Enviador().EnviarAsync(Mensaje with { Para = para }, Token, CancellationToken.None);

        Assert.Equal(ResultadoEnvioCorreo.Rechazado(EnviadorGraph.MotivoDestinoNoValido), resultado);
        Assert.Empty(_graph.Peticiones);
    }

    [Theory]
    [InlineData("", null, EnviadorGraph.MotivoAsuntoNoValido)]
    [InlineData("Candidatura\nBcc: otro@empresa.example", null, EnviadorGraph.MotivoAsuntoNoValido)]
    [InlineData("Candidatura\u2066", null, EnviadorGraph.MotivoAsuntoNoValido)]
    [InlineData("Candidatura", "../CV.pdf", EnviadorGraph.MotivoAdjuntoNoValido)]
    [InlineData("Candidatura", "C:\\CV.pdf", EnviadorGraph.MotivoAdjuntoNoValido)]
    [InlineData("Candidatura", "carpeta/CV.pdf", EnviadorGraph.MotivoAdjuntoNoValido)]
    [InlineData("Candidatura", "CV\u202Efdp.exe", EnviadorGraph.MotivoAdjuntoNoValido)]
    [InlineData("Candidatura", " ", EnviadorGraph.MotivoAdjuntoNoValido)]
    public async Task Enviar_ConAsuntoOAdjuntoNoValidos_EsRechazadoSinPedirNada(string asunto, string? adjunto, string motivo)
    {
        var mensaje = Mensaje with
        {
            Asunto = asunto,
            Adjuntos = adjunto is null ? Mensaje.Adjuntos : [new AdjuntoCorreo(adjunto, [1])]
        };

        Assert.Equal(ResultadoEnvioCorreo.Rechazado(motivo), await Enviador().EnviarAsync(mensaje, Token, CancellationToken.None));
        Assert.Empty(_graph.Peticiones);
    }

    [Fact]
    public async Task Enviar_ConAdjuntosPorEncimaDelTope_EsRechazadoSinPedirNadaYJustoEnElTopeSale()
    {
        Contesta(() => Respuesta(202));
        var grandes = Mensaje with { Adjuntos = [new AdjuntoCorreo("CV.pdf", new byte[Maximo - 10]), new AdjuntoCorreo("Carta.pdf", new byte[11])] };

        var resultado = await Enviador().EnviarAsync(grandes, Token, CancellationToken.None);

        Assert.Equal(ResultadoEnvioCorreo.Rechazado("Los adjuntos pasan de 2,5 MB. El correo no ha salido."), resultado);
        Assert.Empty(_graph.Peticiones);
        var justos = grandes with { Adjuntos = [new AdjuntoCorreo("CV.pdf", new byte[Maximo - 10]), new AdjuntoCorreo("Carta.pdf", new byte[10])] };
        Assert.Equal(DesenlaceEnvio.Aceptado, (await Enviador().EnviarAsync(justos, Token, CancellationToken.None)).Desenlace);
    }

    [Fact]
    public void Manejador_NoSigueRedireccionesNiGuardaCookiesCredencialesNiConexiones()
    {
        using var manejador = EnviadorGraph.CrearManejador();

        Assert.Equal((false, false, false), (manejador.AllowAutoRedirect, manejador.UseCookies, manejador.PreAuthenticate));
        Assert.Null(manejador.Credentials);
        // Cualquiera de los dos a cero hace que SocketsHttpHandler no devuelva la conexión al grupo: nunca se reutiliza.
        Assert.Equal((TimeSpan.Zero, TimeSpan.Zero), (manejador.PooledConnectionLifetime, manejador.PooledConnectionIdleTimeout));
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
