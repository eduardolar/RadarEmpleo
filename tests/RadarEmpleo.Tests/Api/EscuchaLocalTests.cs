using RadarEmpleo.Api.Configuracion;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// En modo Local, «Local» y «Remoto» solo escuchan en la propia máquina (F12, riesgo 8.11): con otra dirección en la
/// configuración la API no arranca ni crea la BD, y con el servidor en marcha se vuelve a mirar lo que escucha de verdad
/// (<see cref="ComprobacionEscuchaDemo.DeLoopback"/>). Nada de esto llega a escuchar fuera de loopback.
/// </summary>
public sealed class EscuchaLocalTests
{
    [Theory]
    [InlineData("Local", "http://0.0.0.0:5190")]
    [InlineData("Remoto", "http://0.0.0.0:5191")]
    [InlineData("Remoto", "http://*:5191")]
    [InlineData("Remoto", "http://+:5191")]
    [InlineData("Local", "http://[::]:5190")]
    [InlineData("Remoto", "http://radar-pc:5191")]
    [InlineData("Local", "http://192.168.1.20:5190")]
    public void EnLocal_UnEndpointFueraDeLoopback_NoArrancaNiCreaLaBd(string endpoint, string url)
    {
        var bd = Path.Combine(Path.GetTempPath(), $"radar-escucha-{Guid.NewGuid():N}.db");
        using var fabrica = new FabricaApi(configuracion: new Dictionary<string, string?>
        {
            ["RadarEmpleo:RutaBaseDatos"] = bd,
            [$"Kestrel:Endpoints:{endpoint}:Url"] = url
        });

        var error = Assert.Throws<InvalidOperationException>(() => fabrica.Services);

        Assert.Equal(ComprobacionEscuchaDemo.MensajeLocal, error.Message);
        Assert.False(File.Exists(bd));
    }

    [Theory]
    [InlineData("http://localhost:5180", true)]
    [InlineData("http://LOCALHOST:5181", true)]
    [InlineData("http://127.0.0.1:5180", true)]
    [InlineData("http://127.0.0.2:5180", true)]
    [InlineData("http://[::1]:5181", true)]
    [InlineData("https://localhost:5181", true)]
    [InlineData("http://0.0.0.0:5180", false)]
    [InlineData("http://[::]:5181", false)]
    [InlineData("http://*:5180", false)]
    [InlineData("http://+:5180", false)]
    [InlineData("http://radar-pc:5180", false)]
    [InlineData("http://radar-pc.tail0000.ts.net:5181", false)]
    [InlineData("http://100.101.102.103:5181", false)]
    [InlineData("http://localhost.otra-web.example:5180", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void DeLoopback_SoloLaPropiaMaquina(string? direccion, bool esperado) =>
        Assert.Equal(esperado, ComprobacionEscuchaDemo.DeLoopback(direccion));
}
