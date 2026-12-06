using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Api.Seguridad;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// Lo que se comprueba al arrancar (ruta de la BD, ejecutor falso) y la regla de <c>Sec-Fetch-Site</c> según el entorno.
/// La «carpeta de datos de verdad» es aquí una carpeta temporal: nunca se usa la real. Va sola (<see cref="ColeccionVariablesDeEntorno"/>)
/// porque dos tests cambian <c>LOCALAPPDATA</c> y <c>USERPROFILE</c> del proceso entero.
/// </summary>
[Collection(nameof(ColeccionVariablesDeEntorno))]
public sealed class ConfiguracionAgentesTests : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"radar-config-{Guid.NewGuid():N}");
    private readonly string _datos;

    public ConfiguracionAgentesTests()
    {
        _datos = Directory.CreateDirectory(Path.Combine(_raiz, "RadarEmpleo")).FullName;
        File.WriteAllText(Path.Combine(_datos, "radar.db"), "BD de mentira");
    }

    public void Dispose()
    {
        foreach (var enlace in Directory.EnumerateDirectories(_raiz).Where(d => new DirectoryInfo(d).LinkTarget is not null
                     || (new DirectoryInfo(d).Attributes & FileAttributes.ReparsePoint) != 0))
            Directory.Delete(enlace);
        Directory.Delete(_raiz, recursive: true);
    }

    [Theory]
    [InlineData("")]
    [InlineData("copias")]
    [InlineData("radar/copias/perfil")]
    public void CopiasDelPerfil_DentroDeCurriculum_NoArranca(string dentro)
    {
        var curriculum = Path.Combine(_raiz, "Curriculum");
        var opciones = new OpcionesRadar
        {
            RutaBaseDatos = Path.Combine(_datos, "radar.db"),
            CarpetaCurriculum = curriculum,
            CarpetaCopiasPerfil = Path.Combine(curriculum, dentro)
        };

        var error = Assert.Throws<InvalidOperationException>(opciones.ExigirCopiasPerfilFueraDeCurriculum);

        Assert.Equal("Las copias del perfil (RadarEmpleo:CarpetaCopiasPerfil, o la carpeta de la base de datos) no pueden ir dentro de la carpeta Curriculum.",
            error.Message);
    }

    [Fact]
    public void CopiasDelPerfil_ConLaBdDentroDeCurriculumYSinCarpetaPropia_NoArranca()
    {
        var curriculum = Path.Combine(_raiz, "Curriculum");
        var opciones = new OpcionesRadar { RutaBaseDatos = Path.Combine(curriculum, "radar", "radar.db"), CarpetaCurriculum = curriculum };

        Assert.Throws<InvalidOperationException>(opciones.ExigirCopiasPerfilFueraDeCurriculum);
    }

    [Fact]
    public void CopiasDelPerfil_FueraDeCurriculum_Arranca()
    {
        var curriculum = Path.Combine(_raiz, "Curriculum");
        var bd = Path.Combine(_datos, "radar.db");

        // Junto a la BD, en una carpeta hermana cuyo nombre empieza igual, y sin carpeta Curriculum configurada.
        new OpcionesRadar { RutaBaseDatos = bd, CarpetaCurriculum = curriculum }.ExigirCopiasPerfilFueraDeCurriculum();
        new OpcionesRadar { RutaBaseDatos = bd, CarpetaCurriculum = curriculum, CarpetaCopiasPerfil = curriculum + "-copias" }
            .ExigirCopiasPerfilFueraDeCurriculum();
        new OpcionesRadar { RutaBaseDatos = bd, CarpetaCopiasPerfil = Path.Combine(curriculum, "copias") }.ExigirCopiasPerfilFueraDeCurriculum();
    }

    [Fact]
    public void CopiasDelPerfil_VanJuntoALaBdSalvoQueSeDigaOtraCarpeta()
    {
        var bd = Path.Combine(_datos, "radar.db");
        var otra = Path.Combine(_raiz, "otras-copias");

        Assert.Equal(Path.Combine(_datos, "copias", "perfil"), new OpcionesRadar { RutaBaseDatos = bd }.CarpetaCopiasPerfilEfectiva());
        Assert.Equal(Path.Combine(_datos, "copias", "perfil"),
            new OpcionesRadar { RutaBaseDatos = bd, CarpetaCopiasPerfil = "  " }.CarpetaCopiasPerfilEfectiva());
        Assert.Equal(otra, new OpcionesRadar { RutaBaseDatos = bd, CarpetaCopiasPerfil = otra }.CarpetaCopiasPerfilEfectiva());
    }

    [Theory]
    [InlineData("x.db;Data Source=C:\\otra\\radar.db")]
    [InlineData("x.db=1")]
    [InlineData("\"x.db\"")]
    [InlineData("x'.db")]
    public void RutaDeLaBd_ConAlgoDeCadenaDeConexion_NoArranca(string ruta)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            new OpcionesRadar { RutaBaseDatos = Path.Combine(Path.GetTempPath(), ruta) }.ExigirRutaBaseDatosValida());
        Assert.Contains("RutaBaseDatos", error.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("sonnet")]
    [InlineData("haiku")]
    [InlineData("claude-haiku-4-5")]
    [InlineData("claude-sonnet-4-5[1m]")]
    public void ModeloDeExtraerRegistro_VacioOUnNombre_Arranca(string? modelo) =>
        ConfiguracionAgentes.ExigirModeloValido(new OpcionesAgentes { ModeloExtraerRegistro = modelo });

    public static TheoryData<string> ModelosQueNoArrancan => new()
    {
        "-p",
        "--dangerously-skip-permissions",
        "son net",
        "Sonnet",
        "sonnet\n--tools",
        "sonnet,haiku",
        new string('a', 51)
    };

    [Theory]
    [MemberData(nameof(ModelosQueNoArrancan))]
    public void ModeloDeExtraerRegistro_QueNoEsUnNombre_NoArranca(string modelo)
    {
        var agentes = new OpcionesAgentes { ModeloExtraerRegistro = modelo, CarpetaDatos = _raiz };

        Assert.Contains("ModeloExtraerRegistro", Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.ExigirModeloValido(agentes)).Message);
        Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.Opciones(agentes, new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") }));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sonnet")]
    [InlineData("claude-sonnet-4-5[1m]")]
    public void ModeloDeRastreo_VacioOUnNombre_Arranca(string? modelo) =>
        ConfiguracionAgentes.ExigirModeloValido(new OpcionesAgentes { ModeloRastreo = modelo });

    [Theory]
    [MemberData(nameof(ModelosQueNoArrancan))]
    public void ModeloDeRastreo_QueNoEsUnNombre_NoArranca(string modelo)
    {
        var agentes = new OpcionesAgentes { ModeloRastreo = modelo, CarpetaDatos = _raiz };

        Assert.Equal("Agentes:ModeloRastreo no es un nombre de modelo válido («sonnet», «haiku», «claude-haiku-4-5»…); déjalo vacío para usar el de por defecto.",
            Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.ExigirModeloValido(agentes)).Message);
        Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.Opciones(agentes, new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") }));
    }

    [Fact]
    public void TopePreparacion_PorDefectoEs4Y50_YElDeLaConfiguracionLlegaAlEjecutor()
    {
        var radar = new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") };

        Assert.Equal(4.50m, ConfiguracionAgentes.Opciones(new OpcionesAgentes { CarpetaDatos = _raiz }, radar).TopePreparacionUsd);
        Assert.Equal(2.50m, ConfiguracionAgentes.Opciones(new OpcionesAgentes { TopePreparacionUsd = 2.50m, CarpetaDatos = _raiz }, radar)
            .TopePreparacionUsd);
    }

    [Fact]
    public void ModeloDeRastreo_LlegaAlEjecutorSinEspaciosYVacioEsNull()
    {
        var radar = new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") };
        var opciones = ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloRastreo = " sonnet ", CarpetaDatos = _raiz }, radar);

        Assert.Equal("sonnet", opciones.ModeloRastreo);
        // Cada tarea, el suyo: el de Rastreo no cambia el de ExtraerRegistro.
        Assert.Null(opciones.ModeloExtraerRegistro);
        Assert.Null(ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloRastreo = " ", CarpetaDatos = _raiz }, radar).ModeloRastreo);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sonnet")]
    [InlineData("claude-sonnet-4-5[1m]")]
    public void ModeloDeRedactar_VacioOUnNombre_Arranca(string? modelo) =>
        ConfiguracionAgentes.ExigirModeloValido(new OpcionesAgentes { ModeloRedactar = modelo });

    [Theory]
    [MemberData(nameof(ModelosQueNoArrancan))]
    public void ModeloDeRedactar_QueNoEsUnNombre_NoArranca(string modelo)
    {
        var agentes = new OpcionesAgentes { ModeloRedactar = modelo, CarpetaDatos = _raiz };

        Assert.Equal("Agentes:ModeloRedactar no es un nombre de modelo válido («sonnet», «haiku», «claude-haiku-4-5»…); déjalo vacío para usar el de por defecto.",
            Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.ExigirModeloValido(agentes)).Message);
        Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.Opciones(agentes, new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") }));
    }

    [Fact]
    public void ModeloDeRedactar_LlegaAlEjecutorSinEspaciosYVacioEsNull()
    {
        var radar = new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") };
        var opciones = ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloRedactar = " sonnet ", CarpetaDatos = _raiz }, radar);

        Assert.Equal("sonnet", opciones.ModeloRedactar);
        // Cada tarea, el suyo: el de Redactar no cambia los otros.
        Assert.Null(opciones.ModeloRastreo);
        Assert.Null(opciones.ModeloExtraerRegistro);
        Assert.Null(ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloRedactar = " ", CarpetaDatos = _raiz }, radar).ModeloRedactar);
        // Y el manejador lo pondrá con ConModelo: solo cambia el modelo de la definición.
        Assert.Equal(RadarEmpleo.Services.Agentes.DefinicionesTareas.Redactar with { Modelo = "sonnet" }, RadarEmpleo.Services.Agentes.DefinicionesTareas.Redactar.ConModelo(opciones.ModeloRedactar));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sonnet")]
    [InlineData("claude-sonnet-4-5[1m]")]
    public void ModeloDeRevisar_VacioOUnNombre_Arranca(string? modelo) =>
        ConfiguracionAgentes.ExigirModeloValido(new OpcionesAgentes { ModeloRevisar = modelo });

    [Theory]
    [MemberData(nameof(ModelosQueNoArrancan))]
    public void ModeloDeRevisar_QueNoEsUnNombre_NoArranca(string modelo)
    {
        var agentes = new OpcionesAgentes { ModeloRevisar = modelo, CarpetaDatos = _raiz };

        Assert.Equal("Agentes:ModeloRevisar no es un nombre de modelo válido («sonnet», «haiku», «claude-haiku-4-5»…); déjalo vacío para usar el de por defecto.",
            Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.ExigirModeloValido(agentes)).Message);
        Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.Opciones(agentes, new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") }));
    }

    [Fact]
    public void ModeloDeRevisar_LlegaAlEjecutorSinEspaciosYVacioEsNull()
    {
        var radar = new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") };
        var opciones = ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloRevisar = " sonnet ", CarpetaDatos = _raiz }, radar);

        Assert.Equal("sonnet", opciones.ModeloRevisar);
        // Cada tarea, el suyo: el de Revisar no cambia el de Redactar ni los otros.
        Assert.Null(opciones.ModeloRedactar);
        Assert.Null(opciones.ModeloRastreo);
        Assert.Null(opciones.ModeloExtraerRegistro);
        Assert.Null(ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloRevisar = " ", CarpetaDatos = _raiz }, radar).ModeloRevisar);
        // Y el manejador lo pondrá con ConModelo: solo cambia el modelo de la definición.
        Assert.Equal(RadarEmpleo.Services.Agentes.DefinicionesTareas.Revisar with { Modelo = "sonnet" }, RadarEmpleo.Services.Agentes.DefinicionesTareas.Revisar.ConModelo(opciones.ModeloRevisar));
    }

    [Fact]
    public void ModeloDeRevisar_EnLaConfiguracionDeSerieVaVacio()
    {
        // Decisión de Eduardo del 30/11: «sonnet» solo si una prueba real lo demuestra; hasta entonces, el de por defecto.
        var configuracion = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: false).Build();

        Assert.Equal("", configuracion["Agentes:ModeloRevisar"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sonnet")]
    [InlineData("claude-sonnet-4-5[1m]")]
    public void ModeloDeMejorarPerfil_VacioOUnNombre_Arranca(string? modelo) =>
        ConfiguracionAgentes.ExigirModeloValido(new OpcionesAgentes { ModeloMejorarPerfil = modelo });

    [Theory]
    [MemberData(nameof(ModelosQueNoArrancan))]
    public void ModeloDeMejorarPerfil_QueNoEsUnNombre_NoArranca(string modelo)
    {
        var agentes = new OpcionesAgentes { ModeloMejorarPerfil = modelo, CarpetaDatos = _raiz };

        Assert.Equal("Agentes:ModeloMejorarPerfil no es un nombre de modelo válido («sonnet», «haiku», «claude-haiku-4-5»…); déjalo vacío para usar el de por defecto.",
            Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.ExigirModeloValido(agentes)).Message);
        Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.Opciones(agentes, new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") }));
    }

    [Fact]
    public void ModeloDeMejorarPerfil_LlegaAlEjecutorSinEspaciosYVacioEsNull()
    {
        var radar = new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") };
        var opciones = ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloMejorarPerfil = " sonnet ", CarpetaDatos = _raiz }, radar);

        Assert.Equal("sonnet", opciones.ModeloMejorarPerfil);
        // Cada tarea, el suyo: el de MejorarPerfil no cambia los otros.
        Assert.Null(opciones.ModeloRevisar);
        Assert.Null(opciones.ModeloRedactar);
        Assert.Null(opciones.ModeloRastreo);
        Assert.Null(opciones.ModeloExtraerRegistro);
        Assert.Null(ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloMejorarPerfil = " ", CarpetaDatos = _raiz }, radar).ModeloMejorarPerfil);
        // Y el manejador lo pondrá con ConModelo: solo cambia el modelo de la definición.
        Assert.Equal(RadarEmpleo.Services.Agentes.DefinicionesTareas.MejorarPerfil with { Modelo = "sonnet" },
            RadarEmpleo.Services.Agentes.DefinicionesTareas.MejorarPerfil.ConModelo(opciones.ModeloMejorarPerfil));
    }

    [Fact]
    public void ModeloDeResponderFormulario_LlegaAlEjecutorSinEspacios_YUnoQueNoEsUnNombreNoArranca()
    {
        var radar = new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") };
        var opciones = ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloResponderFormulario = " haiku ", CarpetaDatos = _raiz }, radar);

        Assert.Equal(("haiku", (string?)null), (opciones.ModeloResponderFormulario, opciones.ModeloMejorarPerfil));
        Assert.Null(ConfiguracionAgentes.Opciones(new OpcionesAgentes { CarpetaDatos = _raiz }, radar).ModeloResponderFormulario);
        Assert.Equal("Agentes:ModeloResponderFormulario no es un nombre de modelo válido («sonnet», «haiku», «claude-haiku-4-5»…); déjalo vacío para usar el de por defecto.",
            Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.ExigirModeloValido(new OpcionesAgentes { ModeloResponderFormulario = "--tools" })).Message);
    }

    [Fact]
    public void ModeloDePrepararEntrevista_LlegaAlEjecutorSinEspaciosYVacioEsNull_YUnoQueNoEsUnNombreNoArranca()
    {
        var radar = new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") };
        var opciones = ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloPrepararEntrevista = " sonnet ", CarpetaDatos = _raiz }, radar);

        Assert.Equal(("sonnet", (string?)null), (opciones.ModeloPrepararEntrevista, opciones.ModeloResponderFormulario));
        Assert.Equal(RadarEmpleo.Services.Agentes.DefinicionesTareas.PrepararEntrevista with { Modelo = "sonnet" },
            RadarEmpleo.Services.Agentes.DefinicionesTareas.PrepararEntrevista.ConModelo(opciones.ModeloPrepararEntrevista));
        Assert.Null(ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloPrepararEntrevista = " ", CarpetaDatos = _raiz }, radar).ModeloPrepararEntrevista);
        Assert.Equal("Agentes:ModeloPrepararEntrevista no es un nombre de modelo válido («sonnet», «haiku», «claude-haiku-4-5»…); déjalo vacío para usar el de por defecto.",
            Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.ExigirModeloValido(new OpcionesAgentes { ModeloPrepararEntrevista = "--tools" })).Message);
        Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.Opciones(
            new OpcionesAgentes { ModeloPrepararEntrevista = "sonnet --tools Bash", CarpetaDatos = _raiz }, radar));
    }

    [Fact]
    public void ModeloDePrepararEntrevista_EnLaConfiguracionDeSerieVaVacio()
    {
        var configuracion = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: false).Build();

        Assert.Equal("", configuracion["Agentes:ModeloPrepararEntrevista"]);
    }

    [Fact]
    public void ModelosDeLinkedIn_LleganAlEjecutorSinEspaciosCadaUnoElSuyo()
    {
        var radar = new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") };
        var opciones = ConfiguracionAgentes.Opciones(
            new OpcionesAgentes { ModeloMejorarLinkedIn = " sonnet ", ModeloMensajeReclutador = " haiku ", CarpetaDatos = _raiz }, radar);

        Assert.Equal(("sonnet", "haiku", (string?)null, (string?)null),
            (opciones.ModeloMejorarLinkedIn, opciones.ModeloMensajeReclutador, opciones.ModeloPrepararEntrevista, opciones.ModeloResponderFormulario));
        var deSerie = ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloMejorarLinkedIn = " ", CarpetaDatos = _raiz }, radar);
        Assert.Equal(((string?)null, (string?)null), (deSerie.ModeloMejorarLinkedIn, deSerie.ModeloMensajeReclutador));
        // Y el manejador lo pondrá con ConModelo: solo cambia el modelo de la definición.
        Assert.Equal(RadarEmpleo.Services.Agentes.DefinicionesTareas.MensajeReclutador with { Modelo = "haiku" },
            RadarEmpleo.Services.Agentes.DefinicionesTareas.MensajeReclutador.ConModelo(opciones.ModeloMensajeReclutador));
    }

    [Theory]
    [InlineData("ModeloMejorarLinkedIn")]
    [InlineData("ModeloMensajeReclutador")]
    public void ModelosDeLinkedIn_UnoQueNoEsUnNombre_NoArranca(string clave)
    {
        var agentes = clave == "ModeloMejorarLinkedIn"
            ? new OpcionesAgentes { ModeloMejorarLinkedIn = "--tools", CarpetaDatos = _raiz }
            : new OpcionesAgentes { ModeloMensajeReclutador = "--tools", CarpetaDatos = _raiz };

        Assert.Equal($"Agentes:{clave} no es un nombre de modelo válido («sonnet», «haiku», «claude-haiku-4-5»…); déjalo vacío para usar el de por defecto.",
            Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.ExigirModeloValido(agentes)).Message);
        Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.Opciones(agentes, new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") }));
    }

    [Fact]
    public void ModelosDeLinkedIn_EnLaConfiguracionDeSerieVanVacios()
    {
        var configuracion = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: false).Build();

        Assert.Equal(("", ""), (configuracion["Agentes:ModeloMejorarLinkedIn"], configuracion["Agentes:ModeloMensajeReclutador"]));
    }

    [Fact]
    public void ModeloDeMejorarPerfil_EnLaConfiguracionDeSerieVaVacio()
    {
        var configuracion = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: false).Build();

        Assert.Equal("", configuracion["Agentes:ModeloMejorarPerfil"]);
    }

    [Fact]
    public void ModeloDeExtraerRegistro_LlegaAlEjecutorSinEspaciosYVacioEsNull()
    {
        var radar = new OpcionesRadar { RutaBaseDatos = Path.Combine(_raiz, "x.db") };
        Assert.Equal("sonnet", ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloExtraerRegistro = " sonnet ", CarpetaDatos = _raiz }, radar).ModeloExtraerRegistro);
        Assert.Null(ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloExtraerRegistro = "", CarpetaDatos = _raiz }, radar).ModeloExtraerRegistro);
        // Con 50 caracteres justos (lo que guarda la ejecución) todavía vale.
        Assert.Equal(50, ConfiguracionAgentes.Opciones(new OpcionesAgentes { ModeloExtraerRegistro = new string('a', 50), CarpetaDatos = _raiz }, radar)
            .ModeloExtraerRegistro!.Length);
    }

    [Fact]
    public void RutaDeLaBd_Normal_Vale()
    {
        new OpcionesRadar { RutaBaseDatos = Path.Combine(Path.GetTempPath(), "radar-x", "radar.db") }.ExigirRutaBaseDatosValida();
        new OpcionesRadar().ExigirRutaBaseDatosValida();
    }

    [Fact]
    public void EsLaDeVerdad_DentroDeLaCarpetaDeDatos()
    {
        Assert.True(ConfiguracionAgentes.EsLaDeVerdad(Path.Combine(_datos, "radar.db"), _datos));
        Assert.True(ConfiguracionAgentes.EsLaDeVerdad(Path.Combine(_datos.ToUpperInvariant(), "otra.db"), _datos));
        Assert.False(ConfiguracionAgentes.EsLaDeVerdad(Path.Combine(_raiz, "temporal.db"), _datos));
    }

    [FactSoloWindows("la identidad del archivo se lee con la API de Windows y la junction se crea con mklink")]
    public void EsLaDeVerdad_PorUnaJunctionHaciaLaCarpetaDeDatos()
    {
        var junction = Path.Combine(_raiz, "atajo");
        RutaSeguraTests.Mklink("/J", junction, _datos);

        Assert.True(ConfiguracionAgentes.EsLaDeVerdad(Path.Combine(junction, "radar.db"), _datos));
        Assert.True(ConfiguracionAgentes.EsLaDeVerdad(Path.Combine(junction, "nueva.db"), _datos));
    }

    /// <summary>Un enlace simbólico fuera de la carpeta de datos que lleva a la BD de verdad, o a una que aún no existe.</summary>
    [FactConEnlacesSimbolicos]
    public void EsLaDeVerdad_UnEnlaceSimbolicoHaciaLaCarpetaDeDatos_AunqueEsteRoto()
    {
        var enlace = Path.Combine(_raiz, "enlace.db");
        File.CreateSymbolicLink(enlace, Path.Combine(_datos, "radar.db"));
        var roto = Path.Combine(_raiz, "roto.db");
        File.CreateSymbolicLink(roto, Path.Combine(_datos, "aun-no-existe.db"));
        var carpeta = Path.Combine(_raiz, "carpeta-enlazada");
        Directory.CreateSymbolicLink(carpeta, _datos);

        Assert.True(ConfiguracionAgentes.EsLaDeVerdad(enlace, _datos));
        Assert.True(ConfiguracionAgentes.EsLaDeVerdad(roto, _datos));
        Assert.True(ConfiguracionAgentes.EsLaDeVerdad(Path.Combine(carpeta, "nueva.db"), _datos));
        Assert.Equal(Path.Combine(_datos, "aun-no-existe.db"), ConfiguracionAgentes.RutaReal(roto));
        Assert.False(ConfiguracionAgentes.EsLaDeVerdad(Path.Combine(_raiz, "otra.db"), _datos));
    }

    [FactSoloWindows("los enlaces duros se crean con mklink y se cuentan con la API de Windows")]
    public void EsLaDeVerdad_UnEnlaceDuro()
    {
        var original = Path.Combine(_raiz, "original.db");
        File.WriteAllText(original, "x");
        var enlace = Path.Combine(_raiz, "enlace.db");
        RutaSeguraTests.Mklink("/H", enlace, original);

        Assert.True(ConfiguracionAgentes.EsLaDeVerdad(enlace, _datos));
        Assert.True(ConfiguracionAgentes.EsLaDeVerdad(original, _datos));
    }

    [FactSoloWindows("la identidad del archivo se lee con la API de Windows y la junction se crea con mklink")]
    public void EsLaDeVerdad_ElMismoArchivoQueLaBdPorDefecto()
    {
        // La BD «por defecto» de la carpeta de datos de mentira, alcanzada por otra ruta (una junction a su carpeta, fuera
        // de la comprobación por texto): la identidad del archivo la delata.
        var junction = Path.Combine(_raiz, "otra-ruta");
        RutaSeguraTests.Mklink("/J", junction, _datos);
        Assert.True(ConfiguracionAgentes.EsLaDeVerdad(Path.Combine(junction, "radar.db"), Path.Combine(_raiz, "RADAREMPLEO")));
    }

    [Fact]
    public void CarpetaDatosPorDefecto_NoSaleDeLasVariablesDeEntorno()
    {
        var antes = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        try
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", _raiz);
            Assert.False(ConfiguracionAgentes.CarpetaDatosPorDefecto().StartsWith(_raiz, StringComparison.OrdinalIgnoreCase));
            Assert.EndsWith("RadarEmpleo", ConfiguracionAgentes.CarpetaDatosPorDefecto());
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", antes);
        }
    }

    [FactSoloWindows("la carpeta del perfil registrado sale del registro de Windows")]
    public void CarpetasDatosPosibles_ConUserprofileCambiado_SigueIncluyendoLaDelPerfilRegistrado()
    {
        var antes = Environment.GetEnvironmentVariable("USERPROFILE");
        var real = ConfiguracionAgentes.CarpetasDatosPosibles();
        try
        {
            // Quien arranca la API cambia %USERPROFILE%: la carpeta del perfil registrado no se mueve.
            Environment.SetEnvironmentVariable("USERPROFILE", _raiz);
            var conCambio = ConfiguracionAgentes.CarpetasDatosPosibles();
            Assert.Equal(2, real.Count);
            Assert.Contains(real[1], conCambio, StringComparer.OrdinalIgnoreCase);
            Assert.False(real[1].StartsWith(_raiz, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Environment.SetEnvironmentVariable("USERPROFILE", antes);
        }
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Production", false)]
    public void SameSiteDesdeElFrontDeDesarrollo_SoloEnDevelopment(string entorno, bool pasa)
    {
        var disponibilidad = new DisponibilidadAgentes(new CanalFijo(), Options.Create(new OpcionesAgentes { Habilitado = true }),
            Options.Create(new OpcionesRadar()), new Entorno(entorno));
        var http = new DefaultHttpContext();
        http.Request.Scheme = "http";
        http.Request.Host = new HostString("localhost", 5180);
        http.Request.Headers["Sec-Fetch-Site"] = "same-site";
        http.Request.Headers.Origin = "http://localhost:4200";

        Assert.Equal(pasa, disponibilidad.Motivo(http) is null);
        // La propia API sigue valiendo en cualquier entorno.
        http.Request.Headers.Origin = "http://localhost:5180";
        Assert.Null(disponibilidad.Motivo(http));
    }

    private sealed class CanalFijo : IClasificadorCanal
    {
        public CanalPeticion Canal(HttpContext http) => CanalPeticion.Local;
    }

    private sealed class Entorno(string nombre) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = nombre;
        public string ApplicationName { get; set; } = "RadarEmpleo";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

/// <summary>
/// Los tests que cambian variables de entorno del proceso (<c>LOCALAPPDATA</c>, <c>USERPROFILE</c>): no van en paralelo
/// con nada, para que ningún otro test (la API, las rutas por defecto, la carpeta temporal) lea las de mentira.
/// </summary>
[CollectionDefinition(nameof(ColeccionVariablesDeEntorno), DisableParallelization = true)]
public sealed class ColeccionVariablesDeEntorno;
