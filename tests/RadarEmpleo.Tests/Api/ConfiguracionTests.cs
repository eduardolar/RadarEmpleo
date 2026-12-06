using Microsoft.Extensions.Configuration;
using RadarEmpleo.Api.Configuracion;

namespace RadarEmpleo.Tests.Api;

/// <summary>Orden de las fuentes de configuración y ruta por defecto de la base de datos.</summary>
public sealed class ConfiguracionTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-config-{Guid.NewGuid():N}");

    public ConfiguracionTests() => Directory.CreateDirectory(_carpeta);

    public void Dispose() => Directory.Delete(_carpeta, recursive: true);

    /// <summary>
    /// Monta la configuración como la de WebApplication (appsettings.json → variables de entorno →
    /// línea de comandos) y añade appsettings.Local.json con <see cref="ConfiguracionLocal.Anadir"/>.
    /// </summary>
    private ConfigurationManager Construir(string[] argumentos,
        string local = """{ "RadarEmpleo": { "RutaBaseDatos": "desde-local.db", "CarpetaCurriculum": "carpeta-local" } }""")
    {
        File.WriteAllText(Path.Combine(_carpeta, "appsettings.json"),
            """{ "RadarEmpleo": { "RutaBaseDatos": "", "CarpetaCurriculum": "", "Modo": "Local" } }""");
        File.WriteAllText(Path.Combine(_carpeta, ConfiguracionLocal.Archivo), local);

        var configuracion = new ConfigurationManager();
        configuracion.SetBasePath(_carpeta);
        configuracion.AddJsonFile("appsettings.json", optional: false, reloadOnChange: false);
        configuracion.AddEnvironmentVariables(prefix: "RADAR_TEST_NO_EXISTE_");
        configuracion.AddCommandLine(argumentos);

        ConfiguracionLocal.Anadir(configuracion);
        return configuracion;
    }

    [Fact]
    public void Anadir_ConArgumentoDeLineaDeComandos_ElArgumentoMandaSobreElLocal()
    {
        var configuracion = Construir(["--RadarEmpleo:RutaBaseDatos=desde-argumento.db"]);

        Assert.Equal("desde-argumento.db", configuracion["RadarEmpleo:RutaBaseDatos"]);
        Assert.Equal("carpeta-local", configuracion["RadarEmpleo:CarpetaCurriculum"]); // el local sí pisa a appsettings.json
        Assert.Equal("Local", configuracion["RadarEmpleo:Modo"]);
    }

    /// <summary>La demo nunca lee las rutas de verdad de Eduardo: con el modo en el entorno o los argumentos, ni se añade.</summary>
    [Theory]
    [InlineData("Demo")]
    [InlineData("demo")]
    [InlineData("OtroModo")]
    public void Anadir_SiElModoNoEsLocal_NoCargaElLocal(string modo)
    {
        var configuracion = Construir([$"--RadarEmpleo:Modo={modo}"]);

        Assert.Equal(("", ""), (configuracion["RadarEmpleo:RutaBaseDatos"], configuracion["RadarEmpleo:CarpetaCurriculum"]));
        Assert.DoesNotContain(configuracion.Sources, f => f is FileConfigurationSource { Path: ConfiguracionLocal.Archivo });
    }

    /// <summary>En la demo va appsettings.Demo.json en el sitio del local: pisa a appsettings.json y los argumentos le mandan.</summary>
    [Fact]
    public void Anadir_EnDemo_CargaElDeLaDemo_YLosArgumentosMandan()
    {
        File.WriteAllText(Path.Combine(_carpeta, ConfiguracionLocal.ArchivoDemo),
            """{ "RadarEmpleo": { "RutaBaseDatos": "desde-demo.db", "CarpetaCurriculum": "carpeta-demo" } }""");

        var configuracion = Construir(["--RadarEmpleo:Modo=Demo", "--RadarEmpleo:RutaBaseDatos=desde-argumento.db"]);

        Assert.Equal(("desde-argumento.db", "carpeta-demo"),
            (configuracion["RadarEmpleo:RutaBaseDatos"], configuracion["RadarEmpleo:CarpetaCurriculum"]));
    }

    [Fact]
    public void Anadir_EnLocal_NoCargaElDeLaDemo()
    {
        File.WriteAllText(Path.Combine(_carpeta, ConfiguracionLocal.ArchivoDemo), """{ "RadarEmpleo": { "CarpetaCurriculum": "carpeta-demo" } }""");

        var configuracion = Construir([]);

        Assert.Equal("carpeta-local", configuracion["RadarEmpleo:CarpetaCurriculum"]);
        Assert.DoesNotContain(configuracion.Sources, f => f is FileConfigurationSource { Path: ConfiguracionLocal.ArchivoDemo });
    }

    /// <summary>
    /// Arrancando la API desde otra carpeta no se carga <c>appsettings.json</c>: sin nada más, <c>AllowedHosts</c> sería «*».
    /// En Local queda <see cref="ConfiguracionLocal.HostsPorDefecto"/>, por debajo de todo: cualquier configuración lo pisa.
    /// </summary>
    [Fact]
    public void Anadir_EnLocal_SinAllowedHosts_PoneLosDeLaMaquina_YCualquierFuenteLosPisa()
    {
        Assert.Equal("localhost;127.0.0.1;[::1]", Construir([])["AllowedHosts"]);
        Assert.Equal("radar.ejemplo.es", Construir([], """{ "AllowedHosts": "radar.ejemplo.es" }""")["AllowedHosts"]);
        Assert.Equal("*", Construir(["--AllowedHosts=*"])["AllowedHosts"]);
    }

    /// <summary>La demo dice el suyo: ni se añade con el modo dicho antes, ni se queda si el modo llega después.</summary>
    [Fact]
    public void EnDemo_NoQuedanLosHostsPorDefecto()
    {
        Assert.Null(Construir(["--RadarEmpleo:Modo=Demo"])["AllowedHosts"]);

        var configuracion = Construir([]);
        configuracion.AddInMemoryCollection(new Dictionary<string, string?> { ["RadarEmpleo:Modo"] = "Demo" });
        ConfiguracionLocal.QuitarEnDemo(configuracion);

        Assert.Null(configuracion["AllowedHosts"]);
    }

    /// <summary>El de la demo publicada: AllowedHosts concreto, sin modo (lo pone la imagen), sin el PC ni el móvil y sin agentes.</summary>
    [Fact]
    public void AppsettingsDemoDelProyecto_HostsConcretos_SinModo_SoloPublico()
    {
        var configuracion = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile(ConfiguracionLocal.ArchivoDemo, optional: false)
            .Build();

        Assert.True(ConfiguracionDemo.HostsConcretos(configuracion["AllowedHosts"]));
        Assert.Null(configuracion["RadarEmpleo:Modo"]);
        Assert.Equal(("", ""), (configuracion["Kestrel:Endpoints:Local:Url"], configuracion["Kestrel:Endpoints:Remoto:Url"]));
        Assert.Equal("false", configuracion["Agentes:Habilitado"], ignoreCase: true);
        Assert.Equal(("/datos/radar.db", "/datos/Curriculum"),
            (configuracion["RadarEmpleo:RutaBaseDatos"], configuracion["RadarEmpleo:CarpetaCurriculum"]));
    }

    /// <summary>En los tests el modo llega después (como la configuración de WebApplicationFactory): se quita al crear la app.</summary>
    [Fact]
    public void QuitarEnDemo_ConElModoQueLlegaDespues_QuitaElLocal()
    {
        var configuracion = Construir([]);
        configuracion.AddInMemoryCollection(new Dictionary<string, string?> { ["RadarEmpleo:Modo"] = "Demo" });
        Assert.Equal("carpeta-local", configuracion["RadarEmpleo:CarpetaCurriculum"]);

        ConfiguracionLocal.QuitarEnDemo(configuracion);

        Assert.Equal(("", "", "Demo"),
            (configuracion["RadarEmpleo:RutaBaseDatos"], configuracion["RadarEmpleo:CarpetaCurriculum"], configuracion["RadarEmpleo:Modo"]));
    }

    [Fact]
    public void QuitarEnDemo_EnLocal_LoDeja()
    {
        var configuracion = Construir([]);

        ConfiguracionLocal.QuitarEnDemo(configuracion);

        Assert.Equal("carpeta-local", configuracion["RadarEmpleo:CarpetaCurriculum"]);
    }

    [Fact]
    public void QuitarEnDemo_SiLaDemoLaPoneElLocal_NoArranca()
    {
        var configuracion = Construir([], """{ "RadarEmpleo": { "Modo": "Demo", "CarpetaCurriculum": "carpeta-local" } }""");

        var error = Assert.Throws<InvalidOperationException>(() => ConfiguracionLocal.QuitarEnDemo(configuracion));

        Assert.Equal(ConfiguracionLocal.MensajeModoEnLocal, error.Message);
    }

    [Fact]
    public void Anadir_SinArgumentos_ElLocalPisaAAppsettings()
    {
        var configuracion = Construir([]);

        Assert.Equal("desde-local.db", configuracion["RadarEmpleo:RutaBaseDatos"]);
    }

    [Fact]
    public void RutaBaseDatosEfectiva_Vacia_UsaLaCarpetaDeDatosLocalesDelUsuario()
    {
        var opciones = new OpcionesRadar { RutaBaseDatos = "" };

        var esperada = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RadarEmpleo", "radar.db");
        Assert.Equal(esperada, opciones.RutaBaseDatosEfectiva());
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\RadarEmpleo\radar.db"),
                opciones.RutaBaseDatosEfectiva(), ignoreCase: true);
        }
    }

    [Fact]
    public void AppsettingsDelProyecto_RutaBaseDatosVacia()
    {
        // Así la ruta sale del código y funciona igual en Windows y en Linux (Render).
        var configuracion = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .Build();

        Assert.Equal("", configuracion["RadarEmpleo:RutaBaseDatos"]);
    }

    [Fact]
    public void AppsettingsDelProyecto_SoloAdmiteHostsLocales()
    {
        // Contra el DNS rebinding: una web cualquiera no puede hablar con la API apuntando su dominio a 127.0.0.1.
        var configuracion = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .Build();

        Assert.Equal("localhost;127.0.0.1;[::1]", configuracion["AllowedHosts"]);
    }
}
