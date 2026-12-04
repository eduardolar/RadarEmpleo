using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// Lo que se comprueba de la sección <c>Correo</c> al arrancar (<see cref="ConfiguracionCorreo.ExigirValida"/>): la
/// carpeta del token y el proveedor falso. Todo con carpetas temporales: nunca la de datos de verdad.
/// </summary>
public sealed class ConfiguracionCorreoTests : IDisposable
{
    private const string MensajeCarpeta = "Correo:CarpetaToken tiene que ser la ruta completa de una carpeta del disco (C:\\…), o vacía para la de por defecto.";

    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"radar-config-correo-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_raiz)) Directory.Delete(_raiz, recursive: true);
    }

    private OpcionesRadar Radar(string modo = "Local") => new()
    {
        Modo = Enum.Parse<ModoEjecucion>(modo),
        RutaBaseDatos = Path.Combine(_raiz, "radar.db"),
        CarpetaCurriculum = Path.Combine(_raiz, "Curriculum")
    };

    private OpcionesCorreo Falso() => new()
    {
        ClientId = "cliente-de-prueba",
        Proveedor = ProveedorCorreo.Falso,
        CarpetaToken = Path.Combine(_raiz, "correo")
    };

    private static string FueraDeTemporal() => Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, $"radar-no-temporal-{Guid.NewGuid():N}");

    [Fact]
    public void Graph_ConLaCarpetaPorDefectoOUnaCompleta_Arranca()
    {
        ConfiguracionCorreo.ExigirValida(new OpcionesCorreo { ClientId = "id" }, Radar());
        ConfiguracionCorreo.ExigirValida(new OpcionesCorreo { ClientId = "id", CarpetaToken = FueraDeTemporal() }, Radar());
    }

    [Fact]
    public void Falso_EnModoLocalConLaBdYLaCarpetaTemporales_Arranca() => ConfiguracionCorreo.ExigirValida(Falso(), Radar());

    [Theory]
    [InlineData("correo")]
    [InlineData("radar/correo")]
    [InlineData("%RADAR_VARIABLE_QUE_NO_EXISTE%/correo")]
    [InlineData(@"\\servidor\c$\correo")]
    [InlineData("//servidor/correo")]
    public void CarpetaDelToken_RelativaDeRedOConUnaVariableSinResolver_NoArranca(string carpeta)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ConfiguracionCorreo.ExigirValida(new OpcionesCorreo { CarpetaToken = carpeta }, Radar()));

        Assert.Equal(MensajeCarpeta, error.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("radar")]
    public void CarpetaDelToken_DentroDeCurriculum_NoArranca(string dentro)
    {
        var radar = Radar();
        var correo = new OpcionesCorreo { CarpetaToken = Path.Combine(radar.CarpetaCurriculum!, dentro) };

        var error = Assert.Throws<InvalidOperationException>(() => ConfiguracionCorreo.ExigirValida(correo, radar));

        Assert.Equal("Correo:CarpetaToken no puede ir dentro de la carpeta Curriculum.", error.Message);
    }

    [Fact]
    public void Falso_EnLaDemo_NoArranca()
    {
        var error = Assert.Throws<InvalidOperationException>(() => ConfiguracionCorreo.ExigirValida(Falso(), Radar("Demo")));

        Assert.Equal("Correo:Proveedor=Falso solo se admite en modo Local.", error.Message);
    }

    [Fact]
    public void Falso_ConUnaBdQueNoEsTemporal_NoArranca()
    {
        var radar = Radar();
        radar.RutaBaseDatos = Path.Combine(FueraDeTemporal(), "radar.db");

        var error = Assert.Throws<InvalidOperationException>(() => ConfiguracionCorreo.ExigirValida(Falso(), radar));

        Assert.Equal("Correo:Proveedor=Falso solo se admite con una base de datos temporal (bajo %TEMP%): usa --RadarEmpleo:RutaBaseDatos.",
            error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Falso_SinCarpetaDelTokenOConUnaQueNoEsTemporal_NoArranca(bool conCarpeta)
    {
        var correo = Falso();
        correo.CarpetaToken = conCarpeta ? FueraDeTemporal() : "";

        var error = Assert.Throws<InvalidOperationException>(() => ConfiguracionCorreo.ExigirValida(correo, Radar()));

        Assert.Equal("Correo:Proveedor=Falso solo se admite con una carpeta del token temporal (bajo %TEMP%): usa --Correo:CarpetaToken.",
            error.Message);
    }

    [Fact]
    public void AvisoDeLaCarpetaDelToken_SoloConGraphYFueraDeLocalAppData()
    {
        Assert.Null(ConfiguracionCorreo.AvisoCarpetaToken(new OpcionesCorreo()));
        Assert.Null(ConfiguracionCorreo.AvisoCarpetaToken(new OpcionesCorreo { Proveedor = ProveedorCorreo.Falso, CarpetaToken = FueraDeTemporal() }));
        Assert.Equal("Correo:CarpetaToken está fuera de %LOCALAPPDATA%: el token del correo (cifrado) se guardará ahí.",
            ConfiguracionCorreo.AvisoCarpetaToken(new OpcionesCorreo { CarpetaToken = FueraDeTemporal() }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(ConfiguracionCorreo.TopeAdjuntosBytes + 1)]
    public void MaximoDeAdjuntos_FueraDeRango_NoArranca(int maximo)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ConfiguracionCorreo.ExigirValida(new OpcionesCorreo { MaximoAdjuntosBytes = maximo }, Radar()));

        Assert.Equal("Correo:MaximoAdjuntosBytes tiene que estar entre 1 y 3000000.", error.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(500)]
    [InlineData(5 * 60 * 1000 + 1)]
    public void TiempoDeEnvio_FueraDeRango_NoArranca(int milisegundos)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ConfiguracionCorreo.ExigirValida(new OpcionesCorreo { TiempoEnvio = TimeSpan.FromMilliseconds(milisegundos) }, Radar()));

        Assert.Equal("Correo:TiempoEnvio tiene que estar entre 00:00:01 y 00:05:00.", error.Message);
    }
}
