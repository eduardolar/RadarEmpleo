using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using RadarEmpleo.Api.Errores;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Movil;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// La API con Kestrel de verdad (<c>WebApplicationFactory.UseKestrel</c>) y los endpoints «Local» y «Remoto» en dos
/// puertos libres (nunca 5180/5181 ni los de la demo): el canal se reconoce por el NOMBRE del endpoint, con el
/// clasificador real. El móvil llega como detrás de <c>tailscale serve</c>: con el <c>Host</c> de <c>Movil:DireccionRemota</c>.
/// </summary>
public sealed class CanalKestrelTests : IDisposable
{
    private static readonly int[] Prohibidos = [4300, 5180, 5181, 5280, 5281];
    private const string Direccion = "radar-pc.tail0000.ts.net";

    private readonly int _puertoLocal;
    private readonly int _puertoRemoto;
    private readonly FabricaApi _fabrica;

    public CanalKestrelTests()
    {
        _puertoLocal = PuertoLibre();
        // Dos puertos distintos aunque el sistema devuelva el mismo dos veces seguidas.
        do _puertoRemoto = PuertoLibre(); while (_puertoRemoto == _puertoLocal);
        _fabrica = new FabricaApi(canal: null, agentes: true, configuracion: new Dictionary<string, string?>
        {
            ["Kestrel:Endpoints:Local:Url"] = $"http://localhost:{_puertoLocal}",
            ["Kestrel:Endpoints:Remoto:Url"] = $"http://localhost:{_puertoRemoto}",
            ["Movil:DireccionRemota"] = Direccion
        });
        _fabrica.UseKestrel();
        _fabrica.StartServer();
    }

    public void Dispose() => _fabrica.Dispose();

    internal static int PuertoLibre()
    {
        while (true)
        {
            using var escucha = new TcpListener(IPAddress.Loopback, 0);
            escucha.Start();
            var puerto = ((IPEndPoint)escucha.LocalEndpoint).Port;
            if (!Prohibidos.Contains(puerto)) return puerto;
        }
    }

    private static HttpClient Cliente(int puerto) => new() { BaseAddress = new Uri($"http://localhost:{puerto}") };

    /// <summary>El remoto con el <c>Host</c> que deja <c>tailscale serve</c>, sin token.</summary>
    private HttpClient ClienteRemoto(HttpClient? http = null)
    {
        http ??= Cliente(_puertoRemoto);
        http.DefaultRequestHeaders.Host = Direccion;
        return http;
    }

    /// <summary>El remoto con el token de un móvil vinculado, como el móvil de verdad (sin él, todo da 401).</summary>
    private HttpClient ClienteMovil()
    {
        var http = ClienteRemoto();
        http.DefaultRequestHeaders.Add(TokenMovilMiddleware.Cabecera, _fabrica.TokenMovil);
        return http;
    }

    [Fact]
    public async Task PorElRemotoSinToken_Da401_YPorElLocalNoLoPide()
    {
        using var remoto = ClienteRemoto();
        using var local = Cliente(_puertoLocal);

        foreach (var ruta in new[] { "/api/candidaturas", "/health" })
        {
            var respuesta = await remoto.GetAsync(ruta, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
            Assert.Equal(CodigosMovil.NoVinculado, (await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("codigo").GetString());
            Assert.Equal(HttpStatusCode.OK, (await local.GetAsync(ruta, TestContext.Current.CancellationToken)).StatusCode);
        }
        using var movil = ClienteMovil();
        Assert.Equal(HttpStatusCode.OK, (await movil.GetAsync("/api/candidaturas", TestContext.Current.CancellationToken)).StatusCode);
    }

    /// <summary>
    /// Para los 413: con <c>Expect: 100-continue</c> el cliente espera la respuesta antes de mandar el cuerpo, pero por
    /// defecto solo 1 s; con el CI cargado lo mandaría igual y el servidor podría cortar la conexión a medias. Aquí, 30 s.
    /// </summary>
    private static HttpClient ClienteQueEspera(int puerto) =>
        new(new SocketsHttpHandler { Expect100ContinueTimeout = TimeSpan.FromSeconds(30) }) { BaseAddress = new Uri($"http://localhost:{puerto}") };

    [Fact]
    public async Task PorElLocal_LosAgentesResponden()
    {
        using var http = Cliente(_puertoLocal);

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/agentes/estado", TestContext.Current.CancellationToken)).StatusCode);
        var info = await http.GetFromJsonAsync<JsonElement>("/api/sistema/info", cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(info.GetProperty("agentesDisponibles").GetBoolean());
        Assert.True(info.GetProperty("desdeElPc").GetBoolean());
        // Pasa el filtro: 404 porque la ejecución no existe.
        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsync("/api/agentes/ejecuciones/1/cancelar",
            new StringContent("{}", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task PorElRemoto_Da403AunqueSeaText()
    {
        using var http = ClienteMovil();

        var estado = await http.GetAsync("/api/agentes/estado", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, estado.StatusCode);
        Assert.Equal(DisponibilidadAgentes.MensajeSoloPc,
            (await estado.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsync("/api/agentes/ejecuciones/1/cancelar",
            new StringContent("{}", Encoding.UTF8, "text/plain"), TestContext.Current.CancellationToken)).StatusCode);
        var info = await http.GetFromJsonAsync<JsonElement>("/api/sistema/info", cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(info.GetProperty("agentesDisponibles").GetBoolean());
        Assert.False(info.GetProperty("desdeElPc").GetBoolean());
        Assert.False(info.GetProperty("agentesHabilitados").GetBoolean());
    }

    /// <summary>
    /// Extraer el registro lanza un agente: por el remoto, 403 sin crear nada (tampoco con otro tipo de contenido); por
    /// el local, 202 con la ejecución. El ejecutor es el falso: no se lanza Claude.
    /// </summary>
    [Fact]
    public async Task ExtraerRegistro_PorElRemotoDa403SinCrearNada_YPorElLocalDa202()
    {
        using var local = Cliente(_puertoLocal);
        using var remoto = ClienteMovil();
        static StringContent Vacio(string tipo = "application/json") => new("{}", Encoding.UTF8, tipo);

        var desdeMovil = await remoto.PostAsync("/api/agentes/extraer-registro", Vacio(), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, desdeMovil.StatusCode);
        Assert.Equal(DisponibilidadAgentes.MensajeSoloPc,
            (await desdeMovil.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await remoto.PostAsync("/api/agentes/extraer-registro", Vacio("text/plain"), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(0, (await local.GetFromJsonAsync<JsonElement>("/api/agentes/ejecuciones", cancellationToken: TestContext.Current.CancellationToken)).GetArrayLength());

        var desdePc = await local.PostAsync("/api/agentes/extraer-registro", Vacio(), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Accepted, desdePc.StatusCode);
        var ejecucion = await desdePc.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("ExtraerRegistro", ejecucion.GetProperty("tarea").GetString());
        Assert.EndsWith($"/api/agentes/ejecuciones/{ejecucion.GetProperty("id").GetInt32()}", desdePc.Headers.Location!.ToString());
        Assert.Equal(1, (await local.GetFromJsonAsync<JsonElement>("/api/agentes/ejecuciones", cancellationToken: TestContext.Current.CancellationToken)).GetArrayLength());
        // La que se ha creado por el local tampoco se ve ni se toca por el remoto.
        Assert.Equal(HttpStatusCode.Forbidden, (await remoto.GetAsync($"/api/agentes/ejecuciones/{ejecucion.GetProperty("id").GetInt32()}", TestContext.Current.CancellationToken)).StatusCode);
    }

    /// <summary>
    /// Lanzar un rastreo lanza un agente que navega y escribe en Curriculum: por el remoto, 403 sin crear nada (tampoco con
    /// otro tipo de contenido); por el local, 202 con la ejecución. El ejecutor es el falso: no se lanza Claude.
    /// </summary>
    [Fact]
    public async Task Rastreo_PorElRemotoDa403SinCrearNada_YPorElLocalDa202()
    {
        using var local = Cliente(_puertoLocal);
        using var remoto = ClienteMovil();
        static StringContent Vacio(string tipo = "application/json") => new("{}", Encoding.UTF8, tipo);

        var desdeMovil = await remoto.PostAsync("/api/agentes/rastreo", Vacio(), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, desdeMovil.StatusCode);
        Assert.Equal(DisponibilidadAgentes.MensajeSoloPc,
            (await desdeMovil.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await remoto.PostAsync("/api/agentes/rastreo", Vacio("text/plain"), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(0, (await local.GetFromJsonAsync<JsonElement>("/api/agentes/ejecuciones", cancellationToken: TestContext.Current.CancellationToken)).GetArrayLength());
        Assert.Empty(Directory.GetFiles(Path.Combine(_fabrica.CarpetaCurriculum, "rastreos"), "rastreo_*_*"));

        var desdePc = await local.PostAsync("/api/agentes/rastreo", Vacio(), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Accepted, desdePc.StatusCode);
        var ejecucion = await desdePc.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Rastreo", ejecucion.GetProperty("tarea").GetString());
        Assert.EndsWith($"/api/agentes/ejecuciones/{ejecucion.GetProperty("id").GetInt32()}", desdePc.Headers.Location!.ToString());
        Assert.Equal(1, (await local.GetFromJsonAsync<JsonElement>("/api/agentes/ejecuciones", cancellationToken: TestContext.Current.CancellationToken)).GetArrayLength());
        // La que se ha creado por el local tampoco se ve ni se toca por el remoto.
        Assert.Equal(HttpStatusCode.Forbidden, (await remoto.GetAsync($"/api/agentes/ejecuciones/{ejecucion.GetProperty("id").GetInt32()}", TestContext.Current.CancellationToken)).StatusCode);
    }

    /// <summary>
    /// Un cuerpo que pasa del máximo de Kestrel (30 MB) da 413 con el problema en español, no un 500. Con
    /// <c>Expect: 100-continue</c> el cliente espera la respuesta antes de mandar el cuerpo: no llegan a viajar los 31 MB.
    /// </summary>
    [Fact]
    public async Task UnCuerpoDeMasDe30MB_Da413()
    {
        using var http = ClienteQueEspera(_puertoLocal);
        using var peticion = new HttpRequestMessage(HttpMethod.Post, "/api/candidaturas")
        {
            Content = new ByteArrayContent(new byte[31_000_000]) { Headers = { ContentType = new("application/json") } }
        };
        peticion.Headers.ExpectContinue = true;

        var respuesta = await http.SendAsync(peticion, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, respuesta.StatusCode);
        Assert.Equal(ManejadorExcepciones.MensajeDemasiadoGrande,
            (await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("detail").GetString());
    }

    /// <summary>Los POST que solo admiten <c>{}</c> no leen más de 1 KB: lo que pase da 413 y no hace nada.</summary>
    [Theory]
    [InlineData("/api/agentes/extraer-registro")]
    [InlineData("/api/agentes/rastreo")]
    [InlineData("/api/agentes/analizar/1")]
    [InlineData("/api/agentes/ejecuciones/1/cancelar")]
    [InlineData("/api/agentes/ejecuciones/1/reintentar")]
    [InlineData("/api/importacion/extraccion/1/previsualizar")]
    [InlineData("/api/rastreos/escanear")]
    [InlineData("/api/rastreos/ofertas/1/detectar")]
    [InlineData("/api/rastreos/ofertas/1/ignorar")]
    public async Task UnPostSinDatos_ConUnCuerpoDeMasDe1KB_Da413(string url)
    {
        using var http = ClienteQueEspera(_puertoLocal);
        using var peticion = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent($$"""{"relleno":"{{new string('x', PeticionVacia.TamanoMaximo)}}"}""", Encoding.UTF8, "application/json")
        };
        peticion.Headers.ExpectContinue = true;

        var respuesta = await http.SendAsync(peticion, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, respuesta.StatusCode);
        Assert.Equal(0, (await http.GetFromJsonAsync<JsonElement>("/api/agentes/ejecuciones", cancellationToken: TestContext.Current.CancellationToken)).GetArrayLength());
    }

    /// <summary>Pedir una preparación no lee más de <see cref="PrepararCandidaturaRequest.TamanoMaximo"/>: lo que pase da 413.</summary>
    [Fact]
    public async Task PedirUnaPreparacion_ConUnCuerpoDemasiadoGrande_Da413()
    {
        using var http = ClienteQueEspera(_puertoLocal);
        var relleno = new string('x', PrepararCandidaturaRequest.TamanoMaximo);
        using var peticion = new HttpRequestMessage(HttpMethod.Post, "/api/candidaturas/1/preparaciones")
        {
            Content = new StringContent($$"""{"rutaCvPartida":"{{relleno}}","stack":"NET","conCarta":false}""", Encoding.UTF8, "application/json")
        };
        peticion.Headers.ExpectContinue = true;

        var respuesta = await http.SendAsync(peticion, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, respuesta.StatusCode);
        Assert.Equal(ManejadorExcepciones.MensajeDemasiadoGrande,
            (await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("detail").GetString());
    }

    /// <summary>Los de los envíos del correo no leen más de lo suyo: lo que pase da 413 y no hace nada.</summary>
    [Theory]
    [InlineData("POST", "/api/candidaturas/1/envios", CrearEnvioRequest.TamanoMaximo)]
    [InlineData("PUT", "/api/envios/1/correo", EditarCorreoEnvioRequest.TamanoMaximo)]
    [InlineData("POST", "/api/envios/1/confirmar", ConfirmarEnvioRequest.TamanoMaximo)]
    [InlineData("POST", "/api/envios/1/ya-enviada", PeticionVacia.TamanoMaximo)]
    [InlineData("POST", "/api/envios/1/no-salio", PeticionVacia.TamanoMaximo)]
    [InlineData("POST", "/api/envios/1/cancelar", PeticionVacia.TamanoMaximo)]
    public async Task LosDeLosEnvios_ConUnCuerpoDemasiadoGrande_Da413(string metodo, string url, int maximo)
    {
        using var http = ClienteQueEspera(_puertoLocal);
        using var peticion = new HttpRequestMessage(new HttpMethod(metodo), url)
        {
            Content = new StringContent($$"""{"relleno":"{{new string('x', maximo)}}"}""", Encoding.UTF8, "application/json")
        };
        peticion.Headers.ExpectContinue = true;

        var respuesta = await http.SendAsync(peticion, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, respuesta.StatusCode);
        Assert.Equal(ManejadorExcepciones.MensajeDemasiadoGrande,
            (await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("detail").GetString());
    }

    /// <summary>
    /// Canjear el código del QR se puede llamar sin token por el remoto: no lee más de
    /// <see cref="CanjearCodigoMovilRequest.TamanoMaximo"/>, lo que pase da 413 y no vincula nada.
    /// </summary>
    [Fact]
    public async Task CanjearPorElRemoto_ConUnCuerpoDemasiadoGrande_Da413()
    {
        using var http = ClienteRemoto(ClienteQueEspera(_puertoRemoto));
        using var peticion = new HttpRequestMessage(HttpMethod.Post, TokenMovilMiddleware.RutaCanjear)
        {
            Content = new StringContent($$"""{"codigo":"{{new string('x', CanjearCodigoMovilRequest.TamanoMaximo)}}"}""", Encoding.UTF8, "application/json")
        };
        peticion.Headers.ExpectContinue = true;

        var respuesta = await http.SendAsync(peticion, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, respuesta.StatusCode);
        Assert.Equal(ManejadorExcepciones.MensajeDemasiadoGrande,
            (await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("detail").GetString());
        using var local = Cliente(_puertoLocal);
        Assert.Equal(0, (await local.GetFromJsonAsync<JsonElement>("/api/movil/dispositivos", cancellationToken: TestContext.Current.CancellationToken)).GetArrayLength());
    }

    [Fact]
    public async Task ElOrigen_SaleDelEndpoint()
    {
        using var local = Cliente(_puertoLocal);
        using var remoto = ClienteMovil();
        const string alta = """{"empresa":"Acme","puesto":"Desarrollador .NET","origen":"Agente"}""";

        var desdePc = await local.PostAsync("/api/candidaturas", new StringContent(alta, Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);
        var desdeMovil = await remoto.PostAsync("/api/candidaturas", new StringContent(alta, Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        Assert.Equal("Manual", (await desdePc.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("origen").GetString());
        Assert.Equal("Movil", (await desdeMovil.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("origen").GetString());
    }

    /// <summary>El 403 entero de <see cref="GuardiaCanalesMiddleware"/>.</summary>
    private static async Task Es403(HttpResponseMessage respuesta, string codigo, string mensaje)
    {
        Assert.Equal(HttpStatusCode.Forbidden, respuesta.StatusCode);
        Assert.Equal("application/problem+json", respuesta.Content.Headers.ContentType?.MediaType);
        var cuerpo = await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((codigo, mensaje, 403), (cuerpo.GetProperty("codigo").GetString(), cuerpo.GetProperty("detail").GetString(),
            cuerpo.GetProperty("status").GetInt32()));
    }

    private static HttpRequestMessage Get(string url, params (string Nombre, string Valor)[] cabeceras)
    {
        var peticion = new HttpRequestMessage(HttpMethod.Get, url);
        foreach (var (nombre, valor) in cabeceras)
        {
            if (nombre == "Host") peticion.Headers.Host = valor;
            else peticion.Headers.Add(nombre, valor);
        }
        return peticion;
    }

    /// <summary>
    /// Un <c>tailscale serve</c> (o cualquier proxy) apuntado por error al puerto del PC llega desde loopback: con sus
    /// cabeceras o el nombre del PC en la tailnet no es el PC, así que ni Claude ni nada (403), tampoco con el token de un móvil.
    /// </summary>
    [Theory]
    [InlineData("Tailscale-User-Login", "ana@ejemplo.example")]
    [InlineData("X-Forwarded-For", "100.101.102.103")]
    [InlineData("X-Forwarded-Proto", "https")]
    [InlineData("Forwarded", "for=100.101.102.103")]
    [InlineData("Host", Direccion)]
    public async Task PorElLocal_ConCabecerasDeProxyOUnHostAjeno_Da403EnTodo(string cabecera, string valor)
    {
        using var local = Cliente(_puertoLocal);

        foreach (var url in new[] { "/api/agentes/estado", "/api/candidaturas", "/health", TokenMovilMiddleware.RutaCanjear })
        {
            await Es403(await local.SendAsync(Get(url, (cabecera, valor)), TestContext.Current.CancellationToken),
                GuardiaCanalesMiddleware.CodigoCanalNoPermitido, GuardiaCanalesMiddleware.MensajeCanalNoPermitido);
            await Es403(await local.SendAsync(Get(url, (cabecera, valor), (TokenMovilMiddleware.Cabecera, _fabrica.TokenMovil)),
                TestContext.Current.CancellationToken), GuardiaCanalesMiddleware.CodigoCanalNoPermitido, GuardiaCanalesMiddleware.MensajeCanalNoPermitido);
        }
        // Sin ellas, el PC sigue entrando, también con el Host del proxy de ng serve.
        Assert.Equal(HttpStatusCode.OK, (await local.SendAsync(Get("/api/agentes/estado", ("Host", "localhost:4200")), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await local.SendAsync(Get("/api/agentes/estado", ("Host", "127.0.0.1")), TestContext.Current.CancellationToken)).StatusCode);
    }

    /// <summary>
    /// Un proceso o una web del PC que llama directo al puerto del móvil (<c>Host: localhost</c>) no pasa, ni con un token
    /// bueno ni a <c>canjear</c>; con el <c>Host</c> de la dirección, el mismo token sí.
    /// </summary>
    [Fact]
    public async Task PorElRemoto_SinElHostDeLaDireccion_Da403AunqueLleveToken()
    {
        using var directo = Cliente(_puertoRemoto);
        directo.DefaultRequestHeaders.Add(TokenMovilMiddleware.Cabecera, _fabrica.TokenMovil);

        foreach (var url in new[] { "/api/candidaturas", "/health" })
            await Es403(await directo.GetAsync(url, TestContext.Current.CancellationToken),
                GuardiaCanalesMiddleware.CodigoCanalNoPermitido, GuardiaCanalesMiddleware.MensajeCanalNoPermitido);
        await Es403(await directo.PostAsync(TokenMovilMiddleware.RutaCanjear, new StringContent("""{"codigo":"x"}""", Encoding.UTF8, "application/json"),
            TestContext.Current.CancellationToken), GuardiaCanalesMiddleware.CodigoCanalNoPermitido, GuardiaCanalesMiddleware.MensajeCanalNoPermitido);

        using var movil = ClienteMovil();
        Assert.Equal(HttpStatusCode.OK, (await movil.GetAsync("/api/candidaturas", TestContext.Current.CancellationToken)).StatusCode);
    }

    /// <summary>Lo que llega por Tailscale Funnel (desde internet) da 403 por los dos canales, con token o sin él.</summary>
    [Fact]
    public async Task ConLaCabeceraDeFunnel_Da403PorLosDosCanales()
    {
        using var local = Cliente(_puertoLocal);
        using var movil = ClienteMovil();

        foreach (var http in new[] { local, movil })
        foreach (var url in new[] { "/api/candidaturas", "/health", "/", TokenMovilMiddleware.RutaCanjear })
            await Es403(await http.SendAsync(Get(url, (GuardiaCanalesMiddleware.CabeceraFunnel, "?1")), TestContext.Current.CancellationToken),
                GuardiaCanalesMiddleware.CodigoFunnel, GuardiaCanalesMiddleware.MensajeFunnel);
    }

    /// <summary>Sin <c>Movil:DireccionRemota</c>, el remoto rechaza todo, con cualquier <c>Host</c> que admita la API.</summary>
    [Fact]
    public async Task SinDireccionRemota_ElRemotoRechazaTodo()
    {
        var puertoLocal = PuertoLibre();
        int puertoRemoto;
        do puertoRemoto = PuertoLibre(); while (puertoRemoto == puertoLocal);
        using var fabrica = new FabricaApi(canal: null, configuracion: new Dictionary<string, string?>
        {
            ["Kestrel:Endpoints:Local:Url"] = $"http://localhost:{puertoLocal}",
            ["Kestrel:Endpoints:Remoto:Url"] = $"http://localhost:{puertoRemoto}",
            ["Movil:DireccionRemota"] = ""
        });
        fabrica.UseKestrel();
        fabrica.StartServer();
        using var remoto = Cliente(puertoRemoto);
        remoto.DefaultRequestHeaders.Add(TokenMovilMiddleware.Cabecera, fabrica.TokenMovil);

        foreach (var host in new[] { "localhost", "127.0.0.1", "[::1]" })
            await Es403(await remoto.SendAsync(Get("/api/candidaturas", ("Host", host)), TestContext.Current.CancellationToken),
                GuardiaCanalesMiddleware.CodigoCanalNoPermitido, GuardiaCanalesMiddleware.MensajeCanalNoPermitido);
        // Un Host que no está en AllowedHosts ni llega: 400.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await remoto.SendAsync(Get("/api/candidaturas", ("Host", Direccion)), TestContext.Current.CancellationToken)).StatusCode);
    }
}
