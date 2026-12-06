using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Services.Avisos;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// Lo que se comprueba de la sección <c>Avisos</c> al arrancar (<see cref="ConfiguracionAvisos.ExigirValida"/>). Solo con
/// rutas: no se crea ninguna carpeta.
/// </summary>
public sealed class ConfiguracionAvisosTests
{
    private const string MensajeFalso =
        "Avisos:Proveedor=Falso solo se admite en modo Local, con la base de datos y Avisos:CarpetaClaves temporales (bajo %TEMP%).";

    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"radar-config-avisos-{Guid.NewGuid():N}");

    private OpcionesRadar Radar(string modo = "Local", string? bd = null) => new()
    {
        Modo = Enum.Parse<ModoEjecucion>(modo),
        RutaBaseDatos = bd ?? Path.Combine(_raiz, "radar.db"),
        CarpetaCurriculum = Path.Combine(_raiz, "Curriculum")
    };

    private OpcionesAvisos Falso(string? carpeta = null) => new() { Proveedor = ProveedorAvisos.Falso, CarpetaClaves = carpeta ?? Path.Combine(_raiz, "avisos") };

    private static string FueraDeTemporal() => Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, $"radar-no-temporal-{Guid.NewGuid():N}");

    [Fact]
    public void ConLaCarpetaPorDefectoOUnaCompleta_YElFalsoConTodoTemporal_Arranca()
    {
        ConfiguracionAvisos.ExigirValida(new OpcionesAvisos(), Radar());
        ConfiguracionAvisos.ExigirValida(new OpcionesAvisos { CarpetaClaves = FueraDeTemporal(), Contacto = "mailto:avisos@example.com" }, Radar());
        ConfiguracionAvisos.ExigirValida(Falso(), Radar());
    }

    [Theory]
    [InlineData("avisos", "Avisos:CarpetaClaves tiene que ser la ruta completa de una carpeta del disco (C:\\…), o vacía para la de por defecto.")]
    [InlineData("%RADAR_VARIABLE_QUE_NO_EXISTE%/avisos", "Avisos:CarpetaClaves tiene que ser la ruta completa de una carpeta del disco (C:\\…), o vacía para la de por defecto.")]
    public void UnaCarpetaQueNoEsCompleta_NoArranca(string carpeta, string mensaje) =>
        Assert.Equal(mensaje, Assert.Throws<InvalidOperationException>(() =>
            ConfiguracionAvisos.ExigirValida(new OpcionesAvisos { CarpetaClaves = carpeta }, Radar())).Message);

    [Fact]
    public void LaCarpetaDentroDeCurriculum_NoArranca() =>
        Assert.Equal("Avisos:CarpetaClaves no puede ir dentro de la carpeta Curriculum.", Assert.Throws<InvalidOperationException>(() =>
            ConfiguracionAvisos.ExigirValida(new OpcionesAvisos { CarpetaClaves = Path.Combine(_raiz, "Curriculum", "avisos") }, Radar())).Message);

    [Theory]
    [InlineData("avisos@example.com")]
    [InlineData("http://example.com")]
    public void UnContactoQueNoEsMailtoNiHttps_NoArranca(string contacto) =>
        Assert.Equal("Avisos:Contacto tiene que empezar por «mailto:» o «https://», o estar vacío.", Assert.Throws<InvalidOperationException>(() =>
            ConfiguracionAvisos.ExigirValida(new OpcionesAvisos { Contacto = contacto }, Radar())).Message);

    [Fact]
    public void ElFalso_EnLaDemo_ConLaBdDeVerdad_OConLaCarpetaFueraDeTemporal_NoArranca()
    {
        Assert.Equal(MensajeFalso, Assert.Throws<InvalidOperationException>(() => ConfiguracionAvisos.ExigirValida(Falso(), Radar("Demo"))).Message);
        Assert.Equal(MensajeFalso, Assert.Throws<InvalidOperationException>(() =>
            ConfiguracionAvisos.ExigirValida(Falso(), Radar(bd: Path.Combine(FueraDeTemporal(), "radar.db")))).Message);
        Assert.Equal(MensajeFalso, Assert.Throws<InvalidOperationException>(() => ConfiguracionAvisos.ExigirValida(Falso(FueraDeTemporal()), Radar())).Message);
        Assert.Equal(MensajeFalso, Assert.Throws<InvalidOperationException>(() =>
            ConfiguracionAvisos.ExigirValida(new OpcionesAvisos { Proveedor = ProveedorAvisos.Falso }, Radar())).Message);
    }
}
