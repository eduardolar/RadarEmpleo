using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// La conexión del correo por la API (<c>/api/correo</c>, F9) con Microsoft y Graph falsos y la carpeta del token
/// temporal de <see cref="FabricaApi"/>: ningún test sale a la red.
/// </summary>
public sealed class CorreoApiTests
{
    private const string UrlEstado = "/api/correo/estado";
    private const string UrlConectar = "/api/correo/conectar";
    private const string UrlCancelar = "/api/correo/cancelar-conexion";
    private const string UrlDesconectar = "/api/correo/desconectar";

    private static FabricaApi Fabrica(CanalPeticion canal = CanalPeticion.Local, string modo = "Local", string clientId = FabricaApi.ClientIdDePrueba) =>
        new(modo: modo, canal: canal, configuracion: new Dictionary<string, string?> { ["Correo:ClientId"] = clientId });

    private static Task<HttpResponseMessage> Post(HttpClient http, string url) => http.PostAsync(url, JsonContent.Create(new { }));

    private static async Task<JsonElement> Leer(HttpResponseMessage respuesta) => await respuesta.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<JsonElement> Estado(HttpClient http) => await http.GetFromJsonAsync<JsonElement>(UrlEstado);

    private static Task<JsonElement> EsperarEstado(HttpClient http, string estado) =>
        Esperar.HastaAsync(() => Estado(http), e => e.GetProperty("estado").GetString() == estado,
            e => $"Se esperaba el correo en {estado} y está en {e.GetProperty("estado").GetString()}");

    private static string[] ArchivosDelToken(FabricaApi fabrica) =>
        Directory.Exists(fabrica.CarpetaToken) ? Directory.GetFiles(fabrica.CarpetaToken) : [];

    /// <summary>Las acciones que dice el estado: conectar, cancelar y desconectar.</summary>
    private static (bool Conectar, bool Cancelar, bool Desconectar) Puede(JsonElement estado) =>
        (estado.GetProperty("puedeConectar").GetBoolean(), estado.GetProperty("puedeCancelar").GetBoolean(),
            estado.GetProperty("puedeDesconectar").GetBoolean());

    private static void AssertSinCodigo(JsonElement estado)
    {
        Assert.Equal(JsonValueKind.Null, estado.GetProperty("codigo").ValueKind);
        Assert.Equal(JsonValueKind.Null, estado.GetProperty("url").ValueKind);
        Assert.Equal(JsonValueKind.Null, estado.GetProperty("expiraEn").ValueKind);
    }

    [Fact]
    public async Task Estado_DesdeElPcSinCuenta_DesconectadoYSePuedeConectar()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();

        var estado = await Estado(http);

        Assert.True(estado.GetProperty("configurado").GetBoolean());
        Assert.Equal("Desconectado", estado.GetProperty("estado").GetString());
        AssertSinCodigo(estado);
        Assert.Equal(JsonValueKind.Null, estado.GetProperty("cuenta").ValueKind);
        Assert.Equal(JsonValueKind.Null, estado.GetProperty("motivo").ValueKind);
        Assert.True(estado.GetProperty("soloACuentaConectada").GetBoolean());
        Assert.Equal((true, false, false), Puede(estado));
    }

    [Fact]
    public async Task Conectar_DaElCodigoLaPaginaYLaCaducidad_YAcabaConectadoSinEnsenarElToken()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var antes = DateTime.UtcNow;

        using var respuesta = await Post(http, UrlConectar);

        Assert.Equal(HttpStatusCode.Accepted, respuesta.StatusCode);
        var conectando = await Leer(respuesta);
        Assert.Equal("Conectando", conectando.GetProperty("estado").GetString());
        Assert.Equal(IdentidadCorreoFalsa.CodigoFijo, conectando.GetProperty("codigo").GetString());
        Assert.Equal(IdentidadCorreoFalsa.UrlFija, conectando.GetProperty("url").GetString());
        var expira = conectando.GetProperty("expiraEn").GetDateTime();
        Assert.Equal(DateTimeKind.Utc, expira.Kind);
        Assert.InRange(expira, antes + IdentidadCorreoFalsa.Validez, DateTime.UtcNow + IdentidadCorreoFalsa.Validez);
        Assert.Equal((false, true, false), Puede(conectando));

        var conectado = await EsperarEstado(http, "Conectado");
        Assert.Equal("persona.ejemplo@outlook.example", conectado.GetProperty("cuenta").GetString());
        Assert.Equal("Persona Ejemplo", conectado.GetProperty("nombre").GetString());
        AssertSinCodigo(conectado);
        Assert.Equal((false, false, true), Puede(conectado));
        Assert.DoesNotContain(IdentidadCorreoFalsa.TokenFijo, await http.GetStringAsync(UrlEstado, TestContext.Current.CancellationToken));
        Assert.Equal(1, fabrica.IdentidadCorreo.Conexiones);
    }

    [Fact]
    public async Task Conectar_DosVeces_DevuelveElMismoCodigoSinEmpezarOtroFlujo()
    {
        using var fabrica = Fabrica();
        fabrica.IdentidadCorreo.EsperarConfirmacion = true;
        using var http = fabrica.CreateClient();

        using var primera = await Post(http, UrlConectar);
        using var segunda = await Post(http, UrlConectar);

        Assert.Equal(HttpStatusCode.Accepted, primera.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, segunda.StatusCode);
        var (uno, dos) = (await Leer(primera), await Leer(segunda));
        Assert.Equal(IdentidadCorreoFalsa.CodigoFijo, dos.GetProperty("codigo").GetString());
        Assert.Equal(uno.GetProperty("expiraEn").GetDateTime(), dos.GetProperty("expiraEn").GetDateTime());
        Assert.Equal(1, fabrica.IdentidadCorreo.Conexiones);

        fabrica.IdentidadCorreo.Confirmar();
        await EsperarEstado(http, "Conectado");
    }

    [Fact]
    public async Task Conectar_YaConectado_200SinOtroFlujo()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        (await Post(http, UrlConectar)).Dispose();
        await EsperarEstado(http, "Conectado");

        using var respuesta = await Post(http, UrlConectar);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal("Conectado", (await Leer(respuesta)).GetProperty("estado").GetString());
        Assert.Equal(1, fabrica.IdentidadCorreo.Conexiones);
    }

    [Fact]
    public async Task Conectar_QueFalla_QuedaEnErrorConSuMotivoYSePuedeVolverAConectar()
    {
        using var fabrica = Fabrica();
        fabrica.IdentidadCorreo.FalloAlConectar = "No se ha dado permiso (falso).";
        using var http = fabrica.CreateClient();

        (await Post(http, UrlConectar)).Dispose();
        var error = await EsperarEstado(http, "Error");

        Assert.Equal("No se ha dado permiso (falso).", error.GetProperty("motivo").GetString());
        AssertSinCodigo(error);
        Assert.Equal((true, false, true), Puede(error));
    }

    [Fact]
    public async Task CancelarConexion_DejaDeEsperarElCodigo_YQuedaDesconectado()
    {
        using var fabrica = Fabrica();
        fabrica.IdentidadCorreo.EsperarConfirmacion = true;
        using var http = fabrica.CreateClient();
        (await Post(http, UrlConectar)).Dispose();

        using var respuesta = await Post(http, UrlCancelar);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var cancelado = await Leer(respuesta);
        Assert.Equal("Desconectado", cancelado.GetProperty("estado").GetString());
        AssertSinCodigo(cancelado);
        Assert.Equal((true, false, false), Puede(cancelado));
        await Esperar.HastaAsync(() => !fabrica.IdentidadCorreo.Esperando, "La identidad falsa sigue esperando el código");
        Assert.Equal("Desconectado", (await Estado(http)).GetProperty("estado").GetString());
        Assert.Empty(ArchivosDelToken(fabrica));
    }

    [Fact]
    public async Task Desconectar_QuitaLaCuentaYBorraLoGuardadoDelToken()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        (await Post(http, UrlConectar)).Dispose();
        await EsperarEstado(http, "Conectado");
        Assert.NotEmpty(ArchivosDelToken(fabrica));

        using var respuesta = await Post(http, UrlDesconectar);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var desconectado = await Leer(respuesta);
        Assert.Equal("Desconectado", desconectado.GetProperty("estado").GetString());
        Assert.Equal(JsonValueKind.Null, desconectado.GetProperty("cuenta").ValueKind);
        Assert.Equal((true, false, false), Puede(desconectado));
        Assert.Equal(1, fabrica.IdentidadCorreo.Quitadas);
        Assert.Empty(ArchivosDelToken(fabrica));
    }

    [Fact]
    public async Task Estado_DesdeElMovilMientrasSeConecta_SeVePeroSinCodigoNiAcciones()
    {
        using var fabrica = Fabrica(CanalPeticion.Remoto);
        fabrica.IdentidadCorreo.EsperarConfirmacion = true;
        await fabrica.Services.GetRequiredService<IConexionCorreo>().EmpezarAsync(CancellationToken.None);
        using var http = fabrica.CreateClient();

        var estado = await Estado(http);

        Assert.Equal("Conectando", estado.GetProperty("estado").GetString());
        AssertSinCodigo(estado);
        Assert.Equal((false, false, false), Puede(estado));
        fabrica.Services.GetRequiredService<IConexionCorreo>().Cancelar();
    }

    public static TheoryData<CanalPeticion, string, string?, string> Prohibidos()
    {
        var datos = new TheoryData<CanalPeticion, string, string?, string>();
        foreach (var url in new[] { UrlConectar, UrlCancelar, UrlDesconectar })
        {
            datos.Add(CanalPeticion.Remoto, "Local", null, url);
            datos.Add(CanalPeticion.Local, "Demo", null, url);
            datos.Add(CanalPeticion.Local, "Local", "cross-site", url);
        }
        return datos;
    }

    [Theory]
    [MemberData(nameof(Prohibidos))]
    public async Task LoQueCambiaAlgo_DesdeElMovilLaDemoOOtraWeb_403SinTocarLaConexion(CanalPeticion canal, string modo, string? sitio, string url)
    {
        using var fabrica = Fabrica(canal, modo);
        using var http = fabrica.CreateClient();
        using var peticion = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(new { }) };
        if (sitio is not null) peticion.Headers.Add("Sec-Fetch-Site", sitio);

        using var respuesta = await http.SendAsync(peticion, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, respuesta.StatusCode);
        var esperado = canal == CanalPeticion.Remoto ? DisponibilidadAgentes.MensajeSoloElPc
            : modo == "Demo" ? DisponibilidadAgentes.MensajeDemo
            : DisponibilidadAgentes.MensajeOtroSitio;
        Assert.Equal(esperado, (await Leer(respuesta)).GetProperty("detail").GetString());
        if (modo == "Local") Assert.Equal(0, fabrica.IdentidadCorreo.Conexiones);
    }

    [Fact]
    public async Task DesdeOtraWebMientrasSeConecta_ElEstadoNoDaElCodigo_YCancelarDa403SinCortarla()
    {
        using var fabrica = Fabrica();
        fabrica.IdentidadCorreo.EsperarConfirmacion = true;
        using var http = fabrica.CreateClient();
        (await Post(http, UrlConectar)).Dispose();

        using var ver = new HttpRequestMessage(HttpMethod.Get, UrlEstado);
        ver.Headers.Add("Sec-Fetch-Site", "cross-site");
        var estado = await Leer(await http.SendAsync(ver, TestContext.Current.CancellationToken));
        using var cancelar = new HttpRequestMessage(HttpMethod.Post, UrlCancelar) { Content = JsonContent.Create(new { }) };
        cancelar.Headers.Add("Sec-Fetch-Site", "cross-site");
        using var respuesta = await http.SendAsync(cancelar, TestContext.Current.CancellationToken);

        Assert.Equal("Conectando", estado.GetProperty("estado").GetString());
        AssertSinCodigo(estado);
        Assert.Equal((false, false, false), Puede(estado));
        Assert.Equal(HttpStatusCode.Forbidden, respuesta.StatusCode);
        Assert.Equal(DisponibilidadAgentes.MensajeOtroSitio, (await Leer(respuesta)).GetProperty("detail").GetString());
        Assert.True(fabrica.IdentidadCorreo.Esperando);
        var desdeElPc = await Estado(http);
        Assert.Equal("Conectando", desdeElPc.GetProperty("estado").GetString());
        Assert.Equal(IdentidadCorreoFalsa.CodigoFijo, desdeElPc.GetProperty("codigo").GetString());
        (await Post(http, UrlCancelar)).Dispose();
    }

    /// <summary>Sin ClientId y desde el móvil manda el 403 de <c>[SoloPc]</c>, no el 409 de <c>[CorreoActivado]</c>.</summary>
    [Fact]
    public async Task SinClientId_DesdeElMovil_Conectar403YNo409()
    {
        using var fabrica = Fabrica(CanalPeticion.Remoto, clientId: "");
        using var http = fabrica.CreateClient();

        using var respuesta = await Post(http, UrlConectar);

        Assert.Equal(HttpStatusCode.Forbidden, respuesta.StatusCode);
        var problema = await Leer(respuesta);
        Assert.Equal(DisponibilidadAgentes.MensajeSoloElPc, problema.GetProperty("detail").GetString());
        Assert.False(problema.TryGetProperty("codigo", out _));
        Assert.Equal(0, fabrica.IdentidadCorreo.Conexiones);
    }

    [Fact]
    public async Task SinClientId_SinConfigurar_YConectarDa409ConSuCodigo()
    {
        using var fabrica = Fabrica(clientId: "");
        using var http = fabrica.CreateClient();

        var estado = await Estado(http);
        using var respuesta = await Post(http, UrlConectar);

        Assert.False(estado.GetProperty("configurado").GetBoolean());
        Assert.Equal("SinConfigurar", estado.GetProperty("estado").GetString());
        Assert.Equal((false, false, false), Puede(estado));
        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        var problema = await Leer(respuesta);
        Assert.Equal(ConexionCorreo.MensajeSinConfigurar, problema.GetProperty("detail").GetString());
        Assert.Equal(CodigosCorreo.SinConfigurar, problema.GetProperty("codigo").GetString());
        Assert.Equal(0, fabrica.IdentidadCorreo.Conexiones);
    }

    [Fact]
    public async Task EnLaDemo_ConClientId_ElCorreoQuedaSinConfigurar()
    {
        using var fabrica = Fabrica(modo: "Demo");
        using var http = fabrica.CreateClient();

        var estado = await Estado(http);

        Assert.False(estado.GetProperty("configurado").GetBoolean());
        Assert.Equal("SinConfigurar", estado.GetProperty("estado").GetString());
        Assert.Equal((false, false, false), Puede(estado));
    }

    [Fact]
    public async Task Conectar_ConUnCuerpoQueNoEsJson_415SinEmpezar()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();

        using var respuesta = await http.PostAsync(UrlConectar, new StringContent("{}", Encoding.UTF8, "text/plain"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, respuesta.StatusCode);
        Assert.Equal(0, fabrica.IdentidadCorreo.Conexiones);
        Assert.Equal("Desconectado", (await Estado(http)).GetProperty("estado").GetString());
    }

    [Fact]
    public void Tests_MicrosoftYGraphSonLosFalsos()
    {
        using var fabrica = Fabrica();

        Assert.IsType<IdentidadCorreoFalsa>(fabrica.Services.GetRequiredService<IIdentidadCorreo>());
        Assert.IsType<EnviadorCorreoFalso>(fabrica.Services.GetRequiredService<IEnviadorCorreo>());
        Assert.Equal(fabrica.CarpetaToken, fabrica.Services.GetRequiredService<OpcionesCorreo>().CarpetaTokenEfectiva());
    }

    /// <summary>Los dos clientes de Graph (enviar y <c>GET /me</c>) van con <see cref="EnviadorGraph.CrearManejador"/>.</summary>
    [Theory]
    [InlineData(ConfiguracionCorreo.ClienteEnvio, 60)]
    [InlineData(ConfiguracionCorreo.ClienteCuenta, 30)]
    public void ClientesDeGraph_SinRedireccionesCookiesNiCredenciales_YConSuTiempo(string nombre, int segundos)
    {
        using var fabrica = Fabrica();

        HttpMessageHandler? manejador = fabrica.Services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(nombre);
        while (manejador is DelegatingHandler intermedio) manejador = intermedio.InnerHandler;
        var sockets = Assert.IsType<SocketsHttpHandler>(manejador);
        Assert.False(sockets.AllowAutoRedirect);
        Assert.False(sockets.UseCookies);
        Assert.Null(sockets.Credentials);
        Assert.False(sockets.PreAuthenticate);
        Assert.Equal(TimeSpan.FromSeconds(segundos), fabrica.Services.GetRequiredService<IHttpClientFactory>().CreateClient(nombre).Timeout);
    }

    [Theory]
    [InlineData(CanalPeticion.Local, "Local", FabricaApi.ClientIdDePrueba, true)]
    [InlineData(CanalPeticion.Remoto, "Local", FabricaApi.ClientIdDePrueba, false)]
    [InlineData(CanalPeticion.Local, "Demo", FabricaApi.ClientIdDePrueba, false)]
    [InlineData(CanalPeticion.Local, "Local", "", false)]
    public async Task SistemaInfo_DiceSiElCorreoEstaDisponibleDesdeAqui(CanalPeticion canal, string modo, string clientId, bool disponible)
    {
        using var fabrica = Fabrica(canal, modo, clientId);
        using var http = fabrica.CreateClient();

        var info = await http.GetFromJsonAsync<JsonElement>("/api/sistema/info", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(disponible, info.GetProperty("correoDisponible").GetBoolean());
    }
}
