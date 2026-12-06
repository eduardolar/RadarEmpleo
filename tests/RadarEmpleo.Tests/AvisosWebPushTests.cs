using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Avisos;

namespace RadarEmpleo.Tests;

/// <summary>
/// Las claves VAPID (DPAPI, en una carpeta temporal) y el emisor de verdad con un manejador HTTP de mentira: nunca sale una
/// petición a internet. Solo en Windows, por DPAPI.
/// </summary>
public sealed class AvisosWebPushTests : IDisposable
{
    private const string MotivoDpapi = "las claves VAPID se cifran con DPAPI";
    private const string Endpoint = "https://fcm.googleapis.com/fcm/send/movil-de-prueba";

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-tests-vapid-{Guid.NewGuid():N}");
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try { if (Directory.Exists(_carpeta)) Directory.Delete(_carpeta, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* temporal: ya lo limpiará el barrido */ }
    }

    [FactSoloWindows(MotivoDpapi)]
    public void LasClaves_SeGeneranLaPrimeraVez_CifradasYSiempreLasMismas()
    {
        var (publica, privada) = new ClavesVapid(_carpeta).Obtener();

        var bytesPublica = Base64Url.DecodeFromChars(publica);
        Assert.Equal((65, (byte)4, 32), (bytesPublica.Length, bytesPublica[0], Base64Url.DecodeFromChars(privada).Length));
        var archivo = File.ReadAllBytes(Path.Combine(_carpeta, ClavesVapid.Archivo));
        Assert.Equal(-1, archivo.AsSpan().IndexOf(Base64Url.DecodeFromChars(privada)));
        Assert.Equal((publica, privada), new ClavesVapid(_carpeta).Obtener());
        Assert.Equal([ClavesVapid.Archivo], Directory.GetFiles(_carpeta).Select(Path.GetFileName));
    }

    [FactSoloWindows(MotivoDpapi)]
    public void UnArchivoQueNoSeLee_Da409_YNoSePisa()
    {
        Directory.CreateDirectory(_carpeta);
        var ruta = Path.Combine(_carpeta, ClavesVapid.Archivo);
        File.WriteAllBytes(ruta, [1, 2, 3]);

        var error = Assert.Throws<ReglaNegocioException>(() => new ClavesVapid(_carpeta).Obtener());

        Assert.Equal(MensajesAvisos.CodigoNoDisponibles, error.Codigo);
        Assert.Equal("Los avisos no funcionan en este PC. No se pueden leer sus claves: borra «vapid.dat» de la carpeta de los avisos y vuelve a activarlos en el móvil.",
            error.Message);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(ruta));
    }

    [FactSoloWindows(MotivoDpapi)]
    public void UnArchivoQueNoSePuedeAbrir_Da409()
    {
        Directory.CreateDirectory(_carpeta);
        var ruta = Path.Combine(_carpeta, ClavesVapid.Archivo);
        File.WriteAllBytes(ruta, [1, 2, 3]);
        using (new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var error = Assert.Throws<ReglaNegocioException>(() => new ClavesVapid(_carpeta).Obtener());
            Assert.Equal(MensajesAvisos.CodigoNoDisponibles, error.Codigo);
        }
        Assert.Equal([1, 2, 3], File.ReadAllBytes(ruta));
    }

    [FactSoloWindows(MotivoDpapi)]
    public async Task ElEmisor_MandaElAvisoCifradoYFirmado_AlServicioDelMovil()
    {
        var servicio = new ServicioAvisosDePrueba(HttpStatusCode.Created);
        var destino = Destino();

        var resultado = await Emisor(servicio).EnviarAsync(destino, """{"notification":{"body":"Hoy: 1 recordatorio."}}""", TimeSpan.FromHours(12), _ct);

        Assert.Equal(ResultadoAviso.Entregado, resultado);
        var peticion = Assert.Single(servicio.Peticiones);
        Assert.Equal((HttpMethod.Post, new Uri(Endpoint)), (peticion.Metodo, peticion.Url));
        Assert.Equal("aes128gcm", peticion.Cabeceras["Content-Encoding"]);
        Assert.Equal("43200", peticion.Cabeceras["TTL"]);
        Assert.StartsWith("vapid t=", peticion.Cabeceras["Authorization"], StringComparison.Ordinal);
        Assert.Contains($", k={new ClavesVapid(_carpeta).Obtener().Publica}", peticion.Cabeceras["Authorization"], StringComparison.Ordinal);
        Assert.Equal(-1, peticion.Cuerpo.AsSpan().IndexOf("recordatorio"u8));
    }

    [FactSoloWindows(MotivoDpapi)]
    public async Task ElEmisor_ConLaSuscripcionCaducada_DiceCaducada_YConOtroError_Fallo()
    {
        var destino = Destino();

        Assert.Equal(ResultadoAviso.Caducada, await Emisor(new ServicioAvisosDePrueba(HttpStatusCode.Gone)).EnviarAsync(destino, "{}", TimeSpan.FromHours(1), _ct));
        Assert.Equal(ResultadoAviso.Caducada, await Emisor(new ServicioAvisosDePrueba(HttpStatusCode.NotFound)).EnviarAsync(destino, "{}", TimeSpan.FromHours(1), _ct));
        Assert.Equal(ResultadoAviso.Fallo, await Emisor(new ServicioAvisosDePrueba(HttpStatusCode.InternalServerError)).EnviarAsync(destino, "{}", TimeSpan.FromHours(1), _ct));
        Assert.Equal(ResultadoAviso.Fallo, await Emisor(new ServicioAvisosDePrueba(null)).EnviarAsync(destino, "{}", TimeSpan.FromHours(1), _ct));
    }

    private EmisorAvisosWebPush Emisor(ServicioAvisosDePrueba servicio) =>
        new(new HttpClient(servicio), new ClavesVapid(_carpeta), new OpcionesAvisos(), NullLogger<EmisorAvisosWebPush>.Instance);

    /// <summary>La suscripción de un móvil inventado: una clave P-256 de verdad (el cifrado la necesita) y su secreto.</summary>
    private static DestinoAviso Destino()
    {
        using var clave = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var q = clave.ExportParameters(false).Q;
        byte[] publica = [4, .. q.X!, .. q.Y!];
        return new DestinoAviso(Endpoint, Base64Url.EncodeToString(publica), Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)));
    }

    /// <summary>El servicio de avisos de mentira: apunta cada petición y contesta con <paramref name="estado"/> (null: sin red).</summary>
    private sealed class ServicioAvisosDePrueba(HttpStatusCode? estado) : HttpMessageHandler
    {
        public List<(HttpMethod Metodo, Uri? Url, Dictionary<string, string> Cabeceras, byte[] Cuerpo)> Peticiones { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage peticion, CancellationToken cancelacion)
        {
            var cabeceras = peticion.Headers.Concat(peticion.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                .ToDictionary(c => c.Key, c => string.Join(",", c.Value), StringComparer.OrdinalIgnoreCase);
            var cuerpo = peticion.Content is null ? [] : await peticion.Content.ReadAsByteArrayAsync(cancelacion);
            Peticiones.Add((peticion.Method, peticion.RequestUri, cabeceras, cuerpo));
            if (estado is not { } codigo) throw new HttpRequestException("Sin red.");
            return new HttpResponseMessage(codigo) { Content = new StringContent("", Encoding.UTF8) };
        }
    }
}
