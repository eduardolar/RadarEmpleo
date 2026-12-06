using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Data;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Demo;
using RadarEmpleo.Services.Ofertas;
using RadarEmpleo.Services.Pdf;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// La demo cerrada (F13, PR 4): los servicios que lanzan procesos o salen a internet se resuelven apagados, la cola de
/// Claude no existe, todo lo que cambia algo de los agentes, las preparaciones, el correo, el perfil y los envíos da 403
/// (aunque la petición se haga pasar por el PC), la documentación da 404 y el canal «Publico» falla cerrado. En Local no
/// cambia nada. Ningún test lanza Claude, Word ni Graph.
/// </summary>
public sealed class DemoSeguridadApiTests
{
    [Fact]
    public void EnDemo_LosServiciosPeligrososSonLosApagados_YNoHayCola()
    {
        using var fabrica = new FabricaApi("Demo");
        var servicios = fabrica.Services;

        Assert.IsType<EjecutorClaudeApagado>(servicios.GetRequiredService<IEjecutorClaude>());
        Assert.IsType<ConversorPdfApagado>(servicios.GetRequiredService<IConversorPdf>());
        Assert.IsType<DescargadorOfertasApagado>(servicios.GetRequiredService<IDescargadorOfertas>());
        Assert.IsType<IdentidadCorreoApagada>(servicios.GetRequiredService<IIdentidadCorreo>());
        Assert.IsType<EnviadorCorreoApagado>(servicios.GetRequiredService<IEnviadorCorreo>());
        var cola = Assert.Single(servicios.GetServices<IHostedService>(), s => s is ConfiguracionDemo.SinCola or ProcesadorEjecuciones);
        Assert.IsType<ConfiguracionDemo.SinCola>(cola);

        // Y los servicios de la API se construyen con ellos: nada falla hasta que se les pide algo.
        using var ambito = servicios.CreateScope();
        Assert.NotNull(ambito.ServiceProvider.GetRequiredService<AgentesService>());
        Assert.NotNull(ambito.ServiceProvider.GetRequiredService<RadarEmpleo.Services.EnviosService>());
        Assert.Equal(EstadoConexionCorreo.SinConfigurar, servicios.GetRequiredService<IConexionCorreo>().Estado().Estado);
    }

    [Fact]
    public async Task LosApagados_LanzanSinHacerNada_ConUnMensajeClaro()
    {
        var sinCancelar = CancellationToken.None;

        await Apagado(Apagados.MensajeClaude, () => new EjecutorClaudeApagado().EjecutarAsync(null!, (_, _) => Assert.Fail("No debe empezar nada."), sinCancelar));
        await Apagado(Apagados.MensajeClaude, () => new EjecutorClaudeApagado().VersionAsync(sinCancelar));
        // Con rutas que existirían si se intentara: no se mira nada antes de lanzar.
        var docx = Path.Combine(Path.GetTempPath(), $"radar-demo-{Guid.NewGuid():N}.docx");
        var pdf = Path.ChangeExtension(docx, ".pdf");
        await Apagado(Apagados.MensajeWord, () => new ConversorPdfApagado().ConvertirAsync(docx, pdf, sinCancelar));
        Assert.False(File.Exists(pdf));
        await Apagado(Apagados.MensajeDescarga, () => new DescargadorOfertasApagado().DescargarAsync("https://empleo.ejemplo.es/a", TipoDescarga.Pagina, sinCancelar));
        await Apagado(Apagados.MensajeCorreo, () => new IdentidadCorreoApagada().ConectarAsync(_ => { Assert.Fail("No debe pedir código."); return Task.CompletedTask; }, sinCancelar));
        await Apagado(Apagados.MensajeCorreo, () => new IdentidadCorreoApagada().TokenSilenciosoAsync("cuenta", sinCancelar));
        await Apagado(Apagados.MensajeCorreo, () => new IdentidadCorreoApagada().QuitarAsync(sinCancelar));
        await Apagado(Apagados.MensajeEnvio, () => new EnviadorCorreoApagado().EnviarAsync(null!, "token", sinCancelar));
    }

    private static async Task Apagado(string mensaje, Func<Task> accion)
    {
        var error = await Assert.ThrowsAsync<ServicioApagadoException>(accion);
        Assert.Equal(mensaje, error.Message);
        Assert.IsAssignableFrom<InvalidOperationException>(error);
    }

    [Fact]
    public void EnLocal_LosServiciosSonLosDeSiempre_YLaColaExiste()
    {
        using var fabrica = new FabricaApi();
        var servicios = fabrica.Services;

        // FabricaApi pone en Local el ejecutor y el correo falsos.
        Assert.IsType<EjecutorClaudeFalso>(servicios.GetRequiredService<IEjecutorClaude>());
        Assert.IsType<ConversorPdfFalso>(servicios.GetRequiredService<IConversorPdf>());
        Assert.IsType<DescargadorOfertasFalso>(servicios.GetRequiredService<IDescargadorOfertas>());
        Assert.IsType<IdentidadCorreoFalsa>(servicios.GetRequiredService<IIdentidadCorreo>());
        Assert.IsType<EnviadorCorreoFalso>(servicios.GetRequiredService<IEnviadorCorreo>());
        Assert.Single(servicios.GetServices<IHostedService>().OfType<ProcesadorEjecuciones>());
        Assert.Empty(servicios.GetServices<IHostedService>().OfType<ConfiguracionDemo.SinCola>());
    }

    /// <summary>Todo lo que lanza Claude, envía, conecta el correo o escribe el perfil, con el filtro que lo para.</summary>
    private static readonly (string Metodo, string Url, bool ConAgentes)[] QueCambian =
    [
        ("POST", "/api/agentes/analizar/1", true),
        ("POST", "/api/agentes/extraer-registro", true),
        ("POST", "/api/agentes/rastreo", true),
        ("POST", "/api/agentes/mejorar-perfil", true),
        ("POST", "/api/agentes/ejecuciones/1/cancelar", true),
        ("POST", "/api/agentes/ejecuciones/1/reintentar", true),
        ("POST", "/api/importacion/extraccion/1/previsualizar", true),
        ("POST", "/api/candidaturas/1/preparaciones", true),
        ("POST", "/api/preparaciones/1/cancelar", true),
        ("POST", "/api/preparaciones/1/reintentar", true),
        ("POST", "/api/preparaciones/1/usar-igualmente", true),
        ("POST", "/api/preparaciones/1/documentos/cv/corregido", true),
        ("POST", "/api/correo/conectar", false),
        ("POST", "/api/correo/cancelar-conexion", false),
        ("POST", "/api/correo/desconectar", false),
        ("PUT", "/api/perfil/secciones/0", false),
        ("POST", "/api/perfil/propuestas/1/aplicar", false),
        ("POST", "/api/candidaturas/1/envios", false),
        ("PUT", "/api/envios/1/correo", false),
        ("POST", "/api/envios/1/confirmar", false),
        ("POST", "/api/envios/1/ya-enviada", false),
        ("POST", "/api/envios/1/no-salio", false),
        ("POST", "/api/envios/1/cancelar", false)
    ];

    /// <summary>
    /// Con el canal Local (alguien que se hace pasar por el PC) los filtros dicen que es la demo; con el público, que no es
    /// el PC. En los dos, 403 y sin tocar la BD, el perfil ni la carpeta del correo.
    /// </summary>
    [Theory]
    [InlineData(CanalPeticion.Local, DisponibilidadAgentes.MensajeApagados, DisponibilidadAgentes.MensajeDemo)]
    [InlineData(CanalPeticion.Publico, DisponibilidadAgentes.MensajeSoloPc, DisponibilidadAgentes.MensajeSoloElPc)]
    public async Task EnDemo_TodoLoQueCambiaAlgo_Da403SinTocarNada(CanalPeticion canal, string conAgentes, string soloPc)
    {
        using var fabrica = new FabricaApi("Demo", canal: canal);
        using var http = fabrica.CreateClient();
        var perfil = Path.Combine(fabrica.CarpetaCurriculum, "perfil-busqueda.md");
        var antes = File.ReadAllBytes(perfil);
        // Lo sembrado por la demo (SembradorAgentesDemo y SembradorEnviosDemo): cuatro ejecuciones, siete preparaciones y los
        // cinco envíos de ejemplo (el 1 es el de las URL): ninguno cambia de estado ni de resumen.
        var factory = fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        var sembrado = await ContarAsync(factory);
        Assert.Equal((4, 7, "1 Enviada, 2 EsperaTuOk, 3 SinConfirmar, 4 Enviada, 5 LoTerminasTu"),
            (sembrado.Ejecuciones, sembrado.Preparaciones, sembrado.Envios));

        foreach (var (metodo, url, agentes) in QueCambian)
        {
            using var peticion = new HttpRequestMessage(new HttpMethod(metodo), url)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            };
            using var respuesta = await http.SendAsync(peticion, TestContext.Current.CancellationToken);

            var detalle = respuesta.StatusCode == HttpStatusCode.Forbidden
                ? (await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("detail").GetString()
                : null;
            Assert.Equal((url, HttpStatusCode.Forbidden, agentes ? conAgentes : soloPc), (url, respuesta.StatusCode, detalle));
        }

        Assert.Equal(sembrado, await ContarAsync(factory));
        Assert.Equal(antes, File.ReadAllBytes(perfil));
        Assert.False(Directory.Exists(fabrica.CarpetaToken));
    }

    /// <summary>Cuántas ejecuciones y preparaciones hay, cada envío con su estado y los resúmenes de los envíos.</summary>
    private static async Task<(int Ejecuciones, int Preparaciones, string Envios, string Resumenes)> ContarAsync(IDbContextFactory<AppDbContext> factory)
    {
        await using var db = await factory.CreateDbContextAsync();
        var envios = await db.Envios.OrderBy(e => e.Id).ToListAsync();
        return (await db.EjecucionesAgente.CountAsync(), await db.Preparaciones.CountAsync(),
            string.Join(", ", envios.Select(e => $"{e.Id} {e.Estado}")), string.Join(", ", envios.Select(e => e.HashResumen)));
    }

    /// <summary>En la demo no hay documentación, aunque la petición diga ser del PC.</summary>
    [Fact]
    public async Task EnDemo_OpenApiYScalar_Dan404()
    {
        using var fabrica = new FabricaApi("Demo");
        using var http = fabrica.CreateClient();

        foreach (var url in new[] { "/openapi/v1.json", "/scalar", "/scalar/", "/scalar/v1" })
            Assert.Equal((url, HttpStatusCode.NotFound), (url, (await http.GetAsync(url, TestContext.Current.CancellationToken)).StatusCode));
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health", TestContext.Current.CancellationToken)).StatusCode);
    }

    /// <summary>
    /// Un registro que llega después de apagarlos (aquí, por los servicios de la fábrica, que van al final) no se cuela: la
    /// demo no arranca ni crea la BD.
    /// </summary>
    [Theory]
    [InlineData("conversor")]
    [InlineData("enviador")]
    [InlineData("cola")]
    public void EnDemo_UnServicioPeligrosoRegistradoDespues_NoArrancaNiCreaLaBd(string cual)
    {
        var bd = Path.Combine(Path.GetTempPath(), $"radar-demo-{Guid.NewGuid():N}.db");
        using var fabrica = new FabricaApi("Demo", configuracion: new Dictionary<string, string?> { ["RadarEmpleo:RutaBaseDatos"] = bd },
            servicios: s =>
            {
                if (cual == "conversor") s.AddSingleton<IConversorPdf>(new ConversorPdfFalso());
                if (cual == "enviador") s.AddSingleton<IEnviadorCorreo>(new EnviadorCorreoFalso());
                if (cual == "cola") s.AddHostedService<ProcesadorEjecuciones>();
            });

        var error = Assert.Throws<InvalidOperationException>(() => fabrica.Services);

        var esperado = cual switch
        {
            "conversor" => ConfiguracionDemo.MensajeNoApagado<IConversorPdf>(),
            "enviador" => ConfiguracionDemo.MensajeNoApagado<IEnviadorCorreo>(),
            _ => ConfiguracionDemo.MensajeCola
        };
        Assert.Equal(esperado, error.Message);
        Assert.False(File.Exists(bd));
    }

    /// <summary>Un modo que no es Local ni Demo no arranca, en vez de adivinar cuál era.</summary>
    [Theory]
    [InlineData("Publica")]
    [InlineData("1")]
    [InlineData("Local,Demo")]
    public void ConUnModoQueNoExiste_NoArrancaNiCreaLaBd(string modo)
    {
        var bd = Path.Combine(Path.GetTempPath(), $"radar-demo-{Guid.NewGuid():N}.db");
        using var fabrica = new FabricaApi(modo, configuracion: new Dictionary<string, string?> { ["RadarEmpleo:RutaBaseDatos"] = bd });

        var error = Assert.Throws<InvalidOperationException>(() => fabrica.Services);

        Assert.Equal(ConfiguracionDemo.MensajeModo, error.Message);
        Assert.False(File.Exists(bd));
    }

    /// <summary><c>--urls</c> o <c>--preferHostingUrls true</c> (aquí, en la configuración de la fábrica): ni arranca ni crea la BD.</summary>
    [Theory]
    [InlineData("urls", "http://127.0.0.1:0")]
    [InlineData("preferHostingUrls", "true")]
    public void EnDemo_ConUrlsOPreferHostingUrls_NoArrancaNiCreaLaBd(string clave, string valor)
    {
        var bd = Path.Combine(Path.GetTempPath(), $"radar-demo-{Guid.NewGuid():N}.db");
        using var fabrica = new FabricaApi("Demo", configuracion: new Dictionary<string, string?>
        {
            ["RadarEmpleo:RutaBaseDatos"] = bd,
            [clave] = valor
        });

        var error = Assert.Throws<InvalidOperationException>(() => fabrica.Services);

        Assert.Equal(ConfiguracionDemo.MensajeEscuchaDelHost(clave), error.Message);
        Assert.False(File.Exists(bd));
    }

    /// <summary>
    /// La red final: si algo que la configuración no ve (aquí, un <c>Listen</c> en el código) hace escuchar en otra
    /// dirección, la app no termina de arrancar.
    /// </summary>
    [Fact]
    public void EnDemoConKestrel_EscucharFueraDePublico_NoArranca()
    {
        using var fabrica = new FabricaApi("Demo", canal: null);
        using var conOtra = fabrica.WithWebHostBuilder(b => b.ConfigureKestrel(k => k.Listen(System.Net.IPAddress.Loopback, 0)));
        conOtra.UseKestrel();

        var error = Assert.Throws<InvalidOperationException>(conOtra.StartServer);

        Assert.Equal(ComprobacionEscuchaDemo.Mensaje, error.Message);
    }

    /// <summary>La demo nunca corre en Development (ni en otro entorno que no sea Production): ni arranca ni crea la BD.</summary>
    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    public void EnDemo_FueraDeProduction_NoArrancaNiCreaLaBd(string entorno)
    {
        var bd = Path.Combine(Path.GetTempPath(), $"radar-demo-{Guid.NewGuid():N}.db");
        using var fabrica = new FabricaApi("Demo", configuracion: new Dictionary<string, string?> { ["RadarEmpleo:RutaBaseDatos"] = bd });
        using var conEntorno = fabrica.WithWebHostBuilder(b => b.UseEnvironment(entorno));

        var error = Assert.Throws<InvalidOperationException>(() => conEntorno.Services);

        Assert.Equal(ConfiguracionDemo.MensajeEntorno, error.Message);
        Assert.False(File.Exists(bd));
    }

    /// <summary>La persona de los nombres de archivo en la demo: la inventada, aunque la configuración diga otra.</summary>
    [Fact]
    public async Task NombreArchivos_EnLaDemo_SiempreElInventado()
    {
        using var fabrica = new FabricaApi("Demo", configuracion: new Dictionary<string, string?> { ["Preparacion:NombreArchivos"] = "Persona_Configurada" });
        using var http = fabrica.CreateClient();

        var info = await http.GetFromJsonAsync<JsonElement>("/api/sistema/info", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ConfiguracionDemo.PersonaDemo, info.GetProperty("nombreArchivos").GetString());
        Assert.Equal("Ejemplo_Persona", ConfiguracionDemo.PersonaDemo);
    }

    /// <summary>El canal público, también en Local, no es el PC: ni documentación, ni agentes, ni «desde el PC».</summary>
    [Fact]
    public async Task PorElCanalPublico_FallaCerrado()
    {
        using var fabrica = new FabricaApi(canal: CanalPeticion.Publico, agentes: true);
        using var http = fabrica.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/scalar/", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/agentes/estado", TestContext.Current.CancellationToken)).StatusCode);
        var info = await http.GetFromJsonAsync<JsonElement>("/api/sistema/info", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((false, false), (info.GetProperty("desdeElPc").GetBoolean(), info.GetProperty("agentesDisponibles").GetBoolean()));
    }

    /// <summary>
    /// Un <c>appsettings.Local.json</c> al lado con las rutas de verdad (aquí, una carpeta inventada): en Local manda sobre la
    /// configuración de la fábrica; en la demo se quita y la Curriculum sigue siendo la temporal.
    /// </summary>
    [Theory]
    [InlineData("Local")]
    [InlineData("Demo")]
    public void ConUnAppsettingsLocal_LaDemoLoIgnora(string modo)
    {
        var carpeta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"radar-demo-local-{Guid.NewGuid():N}")).FullName;
        var deVerdad = Path.Combine(carpeta, "Curriculum-de-verdad");
        try
        {
            File.WriteAllText(Path.Combine(carpeta, ConfiguracionLocal.Archivo),
                JsonSerializer.Serialize(new { RadarEmpleo = new { CarpetaCurriculum = deVerdad }, Preparacion = new { NombreArchivos = "Desde_Local" } }));
            using var fabrica = new FabricaApi(modo);
            using var conLocal = fabrica.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.Add(new JsonConfigurationSource
            {
                Path = ConfiguracionLocal.Archivo,
                FileProvider = new PhysicalFileProvider(carpeta),
                Optional = false
            })));

            var radar = conLocal.Services.GetRequiredService<IOptions<OpcionesRadar>>().Value;

            var esperado = modo == "Local" ? (deVerdad, "Desde_Local") : (fabrica.CarpetaCurriculum, "");
            Assert.Equal(esperado, (radar.CarpetaCurriculum, conLocal.Services.GetRequiredService<IConfiguration>()["Preparacion:NombreArchivos"]));
        }
        finally
        {
            Directory.Delete(carpeta, recursive: true);
        }
    }

    [Theory]
    [InlineData("Local")]
    [InlineData("Remoto")]
    [InlineData("Otro")]
    public void EnDemo_ConOtroEndpointQueElPublico_NoArrancaNiCreaLaBd(string endpoint)
    {
        var bd = Path.Combine(Path.GetTempPath(), $"radar-demo-{Guid.NewGuid():N}.db");
        using var fabrica = new FabricaApi("Demo", configuracion: new Dictionary<string, string?>
        {
            ["RadarEmpleo:RutaBaseDatos"] = bd,
            // Nunca llega a escuchar: la comprobación va antes. El puerto no es ninguno de los de la app ni de la demo.
            [$"Kestrel:Endpoints:{endpoint}:Url"] = "http://127.0.0.1:6199"
        });

        var error = Assert.Throws<InvalidOperationException>(() => fabrica.Services);

        Assert.Equal(ConfiguracionDemo.MensajeEndpoint(endpoint), error.Message);
        Assert.False(File.Exists(bd));
    }

    [Fact]
    public void EnDemo_ConUnaCurriculumFueraDeLaDemo_NoArrancaNiCreaNada()
    {
        var bd = Path.Combine(Path.GetTempPath(), $"radar-demo-{Guid.NewGuid():N}.db");
        var curriculum = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), $"radar-demo-no-existe-{Guid.NewGuid():N}");
        using var fabrica = new FabricaApi("Demo", carpetaCurriculum: curriculum, configuracion: new Dictionary<string, string?>
        {
            ["RadarEmpleo:RutaBaseDatos"] = bd
        });

        var error = Assert.Throws<InvalidOperationException>(() => fabrica.Services);

        Assert.Equal(ConfiguracionDemo.MensajeCurriculum, error.Message);
        Assert.Equal((false, false), (File.Exists(bd), Directory.Exists(curriculum)));
    }

    [Fact]
    public void EnDemo_ConLosAgentesHabilitados_NoArrancaNiCreaLaBd()
    {
        var bd = Path.Combine(Path.GetTempPath(), $"radar-demo-{Guid.NewGuid():N}.db");
        using var fabrica = new FabricaApi("Demo", agentes: true, configuracion: new Dictionary<string, string?>
        {
            ["RadarEmpleo:RutaBaseDatos"] = bd
        });

        var error = Assert.Throws<InvalidOperationException>(() => fabrica.Services);

        Assert.Equal(ConfiguracionDemo.MensajeAgentes, error.Message);
        Assert.False(File.Exists(bd));
    }

    /// <summary>
    /// La demo con Kestrel de verdad, como se despliega: «Local» y «Remoto» vacíos (los de <c>appsettings.json</c> se
    /// apagan así) y solo «Publico», en un puerto libre. Por él responde lo de leer y nada del PC.
    /// </summary>
    [Fact]
    public async Task EnDemoConKestrel_SoloEscuchaElPublico_YFallaCerrado()
    {
        // El sistema elige el puerto (0) y se lee del servidor: ni puertos fijos ni carreras con PuertoLibre.
        using var fabrica = new FabricaApi("Demo", canal: null, configuracion: new Dictionary<string, string?>
        {
            ["Kestrel:Endpoints:Publico:Url"] = "http://127.0.0.1:0"
        });
        fabrica.UseKestrel();
        fabrica.StartServer();
        var direccion = Assert.Single(fabrica.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses);
        using var http = new HttpClient { BaseAddress = new Uri(direccion) };

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health", TestContext.Current.CancellationToken)).StatusCode);
        var info = await http.GetFromJsonAsync<JsonElement>("/api/sistema/info", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(("Demo", false), (info.GetProperty("modo").GetString(), info.GetProperty("desdeElPc").GetBoolean()));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/scalar/", TestContext.Current.CancellationToken)).StatusCode);
        var analizar = await http.PostAsync("/api/agentes/analizar/1", new StringContent("{}", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);
        Assert.Equal((HttpStatusCode.Forbidden, DisponibilidadAgentes.MensajeSoloPc),
            (analizar.StatusCode, (await analizar.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("detail").GetString()));
    }
}

/// <summary>
/// <see cref="ConfiguracionDemo.ExigirArranqueSeguro"/> sin arrancar la API: la BD por defecto no se prueba arrancando, para
/// que un fallo de la comprobación nunca llegue a abrirla. Va con los tests que cambian <c>LOCALAPPDATA</c> y
/// <c>USERPROFILE</c>, de los que sale la carpeta de datos por defecto.
/// </summary>
[Collection(nameof(ColeccionVariablesDeEntorno))]
public sealed class ArranqueDemoTests
{
    private static readonly OpcionesAgentes SinAgentes = new();
    private const string Produccion = "Production";
    /// <summary>La configuración de Kestrel de una demo bien montada: solo «Publico».</summary>
    private static readonly IConfiguration SinLocal = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Kestrel:Endpoints:Publico:Url"] = "http://0.0.0.0:6198",
            ["AllowedHosts"] = "radar-demo.ejemplo.es"
        }).Build();

    [Fact]
    public void EnDemo_SinUrlDePublico_NoArranca()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ConfiguracionDemo.ExigirArranqueSeguro(Demo(), SinAgentes, new ConfigurationBuilder().Build(), Produccion));

        Assert.Equal(ConfiguracionDemo.MensajePublicoSinUrl, error.Message);
    }

    /// <summary>
    /// <c>--urls</c>, <c>ASPNETCORE_URLS</c>, <c>ASPNETCORE_HTTP_PORTS</c> (la imagen aspnet de Docker pone 8080) o
    /// <c>--preferHostingUrls true</c> harían escuchar fuera de «Publico».
    /// </summary>
    [Theory]
    [InlineData("urls", "http://0.0.0.0:6197", "urls")]
    [InlineData("URLS", "http://0.0.0.0:6197", "urls")]
    [InlineData("http_ports", "8080", "http_ports")]
    [InlineData("HTTP_PORTS", "8080", "http_ports")]
    [InlineData("https_ports", "8443", "https_ports")]
    [InlineData("preferHostingUrls", "true", "preferHostingUrls")]
    [InlineData("preferHostingUrls", "True", "preferHostingUrls")]
    [InlineData("preferHostingUrls", "1", "preferHostingUrls")]
    [InlineData("preferHostingUrls", "yes", "preferHostingUrls")]
    public void EnDemo_ConOtraEscuchaDelHost_NoArranca(string clave, string valor, string esperada)
    {
        var configuracion = new ConfigurationBuilder().AddConfiguration(SinLocal)
            .AddInMemoryCollection(new Dictionary<string, string?> { [clave] = valor }).Build();

        var error = Assert.Throws<InvalidOperationException>(() => ConfiguracionDemo.ExigirArranqueSeguro(Demo(), SinAgentes, configuracion, Produccion));

        Assert.Equal(ConfiguracionDemo.MensajeEscuchaDelHost(esperada), error.Message);
    }

    [Theory]
    [InlineData("preferHostingUrls", "false")]
    [InlineData("preferHostingUrls", " False ")]
    [InlineData("preferHostingUrls", "")]
    [InlineData("urls", "")]
    [InlineData("http_ports", " ")]
    public void EnDemo_ConLasEscuchasDelHostVaciasOApagadas_Arranca(string clave, string valor) =>
        ConfiguracionDemo.ExigirArranqueSeguro(Demo(), SinAgentes, new ConfigurationBuilder().AddConfiguration(SinLocal)
            .AddInMemoryCollection(new Dictionary<string, string?> { [clave] = valor }).Build(), Produccion);

    public static TheoryData<string[], string, bool> Direcciones => new()
    {
        { ["http://0.0.0.0:8080"], "http://0.0.0.0:8080", true },
        { ["http://[::]:8080"], "http://*:8080", true },
        { ["http://0.0.0.0:8080", "http://0.0.0.0:5196"], "http://0.0.0.0:8080", false },
        { ["https://0.0.0.0:8080"], "http://0.0.0.0:8080", false },
        { ["http://127.0.0.1:54321"], "http://127.0.0.1:0", true },
        { ["http://127.0.0.1:54321", "http://127.0.0.1:54322"], "http://127.0.0.1:0", false },
        { ["http://[::1]:54321"], "http://127.0.0.1:0", false },
        { ["http://0.0.0.0:8080"], "", false }
    };

    [Theory]
    [MemberData(nameof(Direcciones))]
    public void SoloPublico_SoloLasDireccionesDePublico(string[] direcciones, string publico, bool esperado) =>
        Assert.Equal(esperado, ComprobacionEscuchaDemo.SoloPublico(direcciones, publico));

    public static TheoryData<string?> RutasDeVerdad => new()
    {
        (string?)null,
        "",
        "   ",
        Path.Combine(ConfiguracionAgentes.CarpetaDatosPorDefecto(), "radar.db"),
        Path.Combine(ConfiguracionAgentes.CarpetaDatosPorDefecto(), "demo", "radar-demo.db")
    };

    [Theory]
    [MemberData(nameof(RutasDeVerdad))]
    public void EnDemo_ConLaBdPorDefecto_NoArranca(string? ruta)
    {
        var radar = new OpcionesRadar { Modo = ModoEjecucion.Demo, RutaBaseDatos = ruta };

        var error = Assert.Throws<InvalidOperationException>(() => ConfiguracionDemo.ExigirArranqueSeguro(radar, SinAgentes, SinLocal, Produccion));

        Assert.Equal(ConfiguracionDemo.MensajeBaseDatos, error.Message);
    }

    [Theory]
    [InlineData("Local")]
    [InlineData("Remoto")]
    [InlineData("Movil")]
    public void EnDemo_ConOtroEndpointQueElPublico_NoArranca(string endpoint)
    {
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Kestrel:Endpoints:Publico:Url"] = "http://0.0.0.0:6198",
            ["Kestrel:Endpoints:Local:Url"] = "",
            [$"Kestrel:Endpoints:{endpoint}:Url"] = "http://0.0.0.0:6199"
        }).Build();

        var error = Assert.Throws<InvalidOperationException>(() => ConfiguracionDemo.ExigirArranqueSeguro(Demo(), SinAgentes, configuracion, Produccion));

        Assert.Equal(ConfiguracionDemo.MensajeEndpoint(endpoint), error.Message);
    }

    [Fact]
    public void EnDemo_ConSoloElPublico_YLosDemasVacios_Arranca()
    {
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Kestrel:Endpoints:Publico:Url"] = "http://0.0.0.0:6198",
            ["Kestrel:Endpoints:Local:Url"] = "",
            ["Kestrel:Endpoints:Remoto:Url"] = " ",
            ["AllowedHosts"] = "radar-demo.ejemplo.es"
        }).Build();

        ConfiguracionDemo.ExigirArranqueSeguro(Demo(), SinAgentes, configuracion, Produccion);
    }

    /// <summary>En la demo se quitan los endpoints vacíos (Kestrel no los admite) y se deja todo lo demás; en Local, nada.</summary>
    [Theory]
    [InlineData("Demo")]
    [InlineData("Local")]
    public void SeccionKestrel_EnDemoQuitaLosEndpointsVacios(string modo)
    {
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RadarEmpleo:Modo"] = modo,
            ["Kestrel:Endpoints:Publico:Url"] = "http://0.0.0.0:6198",
            ["Kestrel:Endpoints:Local:Url"] = "",
            ["Kestrel:Endpoints:Remoto:Url"] = "",
            ["Kestrel:Endpoints:Remoto:Protocols"] = "Http1",
            ["Kestrel:Limits:MaxRequestBodySize"] = "65536"
        }).Build();

        var seccion = ConfiguracionDemo.SeccionKestrel(configuracion);

        var esperado = modo == "Demo"
            ? new[] { "Endpoints:Publico:Url=http://0.0.0.0:6198", "Limits:MaxRequestBodySize=65536" }
            : ["Endpoints:Local:Url=", "Endpoints:Publico:Url=http://0.0.0.0:6198", "Endpoints:Remoto:Protocols=Http1", "Endpoints:Remoto:Url=",
                "Limits:MaxRequestBodySize=65536"];
        Assert.Equal(esperado, seccion.AsEnumerable(makePathsRelative: true).Where(p => p.Value is not null)
            .Select(p => $"{p.Key}={p.Value}").Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EnDemo_ConLosAgentesHabilitados_NoArranca()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ConfiguracionDemo.ExigirArranqueSeguro(Demo(), new OpcionesAgentes { Habilitado = true }, SinLocal, Produccion));

        Assert.Equal(ConfiguracionDemo.MensajeAgentes, error.Message);
    }

    [Fact]
    public void EnDemo_ConSuBdYSinLocalNiAgentes_Arranca() =>
        ConfiguracionDemo.ExigirArranqueSeguro(Demo(), SinAgentes, SinLocal, Produccion);

    /// <summary>El nombre del entorno no distingue mayúsculas, como <c>IsProduction()</c>.</summary>
    [Theory]
    [InlineData("Production")]
    [InlineData("production")]
    [InlineData("PRODUCTION")]
    public void EnDemo_EnProductionConCualquierMayuscula_Arranca(string entorno) =>
        ConfiguracionDemo.ExigirArranqueSeguro(Demo(), SinAgentes, SinLocal, entorno);

    [Fact]
    public void EnDemo_FueraDeProduction_NoArranca()
    {
        var error = Assert.Throws<InvalidOperationException>(() => ConfiguracionDemo.ExigirArranqueSeguro(Demo(), SinAgentes, SinLocal, "Development"));

        Assert.Equal(ConfiguracionDemo.MensajeEntorno, error.Message);
    }

    /// <summary>
    /// En Local no se mira nada de esto: la BD por defecto, el endpoint «Local» y los agentes son lo normal. Solo que
    /// <c>AllowedHosts</c> sea concreto (<see cref="HostsPermitidosApiTests"/>).
    /// </summary>
    [Fact]
    public void EnLocal_NoCambiaNada()
    {
        var conLocal = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Kestrel:Endpoints:Local:Url"] = "http://localhost:6199",
                ["AllowedHosts"] = ConfiguracionLocal.HostsPorDefecto
            }).Build();

        ConfiguracionDemo.ExigirArranqueSeguro(new OpcionesRadar(), new OpcionesAgentes { Habilitado = true }, conLocal, "Development");
    }

    private static OpcionesRadar Demo() => new()
    {
        Modo = ModoEjecucion.Demo,
        RutaBaseDatos = Path.Combine(Path.GetTempPath(), $"radar-demo-{Guid.NewGuid():N}.db"),
        CarpetaCurriculum = Path.Combine(Path.GetTempPath(), $"radar-demo-curriculum-{Guid.NewGuid():N}")
    };

    private static string Perfil => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Una carpeta que no está en %TEMP% ni en el perfil (la raíz del disco). No se crea nada.</summary>
    private static string FueraDelPerfil => Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, $"radar-demo-{Guid.NewGuid():N}");

    /// <summary>Curriculum que no son de la demo: vacía, la de Eduardo, otra del perfil o la propia carpeta de la BD.</summary>
    public static TheoryData<string?, string?> CurriculumsAjenas()
    {
        var enElPerfil = Path.Combine(Perfil, $"radar-demo-{Guid.NewGuid():N}");
        var fuera = FueraDelPerfil;
        return new()
        {
            { null, null },
            { "  ", null },
            { Path.Combine(Perfil, "Desktop", "Curriculum"), null },
            { Path.Combine(Perfil, "Desktop", "Curriculum", "radar"), null },
            { Path.Combine(ConfiguracionAgentes.CarpetaDatosPorDefecto(), "Curriculum"), null },
            { enElPerfil, null },
            // Junto a la BD de la demo, pero en el perfil.
            { Path.Combine(enElPerfil, "Curriculum"), Path.Combine(enElPerfil, "radar-demo.db") },
            // La carpeta de la BD no es una Curriculum: tiene que ir dentro.
            { fuera, Path.Combine(fuera, "radar-demo.db") }
        };
    }

    [Theory]
    [MemberData(nameof(CurriculumsAjenas))]
    public void EnDemo_ConUnaCurriculumQueNoEsSuya_NoArranca(string? curriculum, string? bd)
    {
        var radar = Demo();
        radar.CarpetaCurriculum = curriculum;
        if (bd is not null) radar.RutaBaseDatos = bd;

        var error = Assert.Throws<InvalidOperationException>(() => ConfiguracionDemo.ExigirArranqueSeguro(radar, SinAgentes, SinLocal, Produccion));

        Assert.Equal(ConfiguracionDemo.MensajeCurriculum, error.Message);
    }

    /// <summary>
    /// En el temporal (dentro del perfil del registro en Windows, y junto a la BD en Linux) o junto a su BD fuera del perfil,
    /// sí. No hace falta que existan.
    /// </summary>
    [Fact]
    public void EnDemo_ConUnaCurriculumTemporalOJuntoASuBd_Arranca()
    {
        ConfiguracionDemo.ExigirArranqueSeguro(Demo(), SinAgentes, SinLocal, Produccion);
        var fuera = FueraDelPerfil;
        ConfiguracionDemo.ExigirArranqueSeguro(new OpcionesRadar
        {
            Modo = ModoEjecucion.Demo,
            RutaBaseDatos = Path.Combine(fuera, "radar-demo.db"),
            CarpetaCurriculum = Path.Combine(fuera, "Curriculum")
        }, SinAgentes, SinLocal, Produccion);
    }

    /// <summary>
    /// TMP y TEMP los pone quien arranca la API (con TMP=TEMP=%LOCALAPPDATA%, cualquier carpeta de ahí «sería temporal»): la
    /// regla no los mira. Una Curriculum en %LOCALAPPDATA% fuera del temporal del perfil no arranca aunque la BD sea temporal.
    /// Aquí no se cambian las variables: los demás tests corren a la vez y usan la carpeta temporal.
    /// </summary>
    [Fact]
    public void EnDemo_UnaCurriculumDelPerfilFueraDeSuTemporal_NoArranca()
    {
        var radar = Demo();
        radar.CarpetaCurriculum = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            $"radar-demo-no-existe-{Guid.NewGuid():N}");

        var error = Assert.Throws<InvalidOperationException>(() => ConfiguracionDemo.ExigirArranqueSeguro(radar, SinAgentes, SinLocal, Produccion));

        Assert.Equal(ConfiguracionDemo.MensajeCurriculum, error.Message);
    }

    [Fact]
    public void EnDemo_ConLaBdEnLaRaizDeUnaUnidad_NoArranca()
    {
        var radar = Demo();
        radar.RutaBaseDatos = Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, $"radar-demo-{Guid.NewGuid():N}.db");

        var error = Assert.Throws<InvalidOperationException>(() => ConfiguracionDemo.ExigirArranqueSeguro(radar, SinAgentes, SinLocal, Produccion));

        Assert.Equal(ConfiguracionDemo.MensajeBaseDatosEnRaiz, error.Message);
    }

    /// <summary>Un enlace en %TEMP% que lleva al perfil (aquí, a una carpeta que no existe) no cuenta como temporal.</summary>
    [FactConEnlacesSimbolicos]
    public void EnDemo_ConUnEnlaceEnTempHaciaElPerfil_NoArranca()
    {
        var carpeta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"radar-demo-{Guid.NewGuid():N}")).FullName;
        try
        {
            var enlace = Path.Combine(carpeta, "Curriculum");
            Directory.CreateSymbolicLink(enlace, Path.Combine(Perfil, $"radar-demo-no-existe-{Guid.NewGuid():N}"));
            var radar = Demo();
            radar.RutaBaseDatos = Path.Combine(carpeta, "radar-demo.db");
            radar.CarpetaCurriculum = enlace;

            var error = Assert.Throws<InvalidOperationException>(() => ConfiguracionDemo.ExigirArranqueSeguro(radar, SinAgentes, SinLocal, Produccion));

            Assert.Equal(ConfiguracionDemo.MensajeCurriculum, error.Message);
        }
        finally
        {
            Directory.Delete(carpeta, recursive: true);
        }
    }
}
