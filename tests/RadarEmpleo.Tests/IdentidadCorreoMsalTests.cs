using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Identity.Client;
using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="IdentidadCorreoMsal"/> sin salir a la red: la caché cifrada con DPAPI (solo en Windows) y lo que se lee de
/// <c>GET /me</c> con un <see cref="HttpMessageHandler"/> falso. Ninguna petición llega a Microsoft: las de MSAL pasan
/// por <see cref="FabricaHttpMsal"/>, que las apunta y no contesta.
/// </summary>
public sealed class IdentidadCorreoMsalTests : IDisposable
{
    private const string Token = "eyJ0b2tlbi1kZS1wcnVlYmEi";

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-msal-tests-{Guid.NewGuid():N}");
    private readonly ManejadorFalso _graph = new();
    private readonly FabricaHttpMsal _msal = new();

    public void Dispose()
    {
        try { Directory.Delete(_carpeta, recursive: true); } catch (DirectoryNotFoundException) { /* no se llegó a crear */ }
    }

    private IdentidadCorreoMsal Identidad() =>
        new(new OpcionesCorreo { ClientId = "00000000-0000-0000-0000-000000000001", CarpetaToken = _carpeta }, new HttpClient(_graph),
            NullLogger<IdentidadCorreoMsal>.Instance, _msal);

    [FactSoloWindows("la caché del token se cifra con DPAPI")]
    public async Task Cache_SeGuardaCifradaYSoloLaLeeElMismoUsuario()
    {
        var secreto = Encoding.UTF8.GetBytes("""{"AccessToken":{"secreto":"token-de-prueba-en-claro"}}""");

        (await IdentidadCorreoMsal.CrearCacheAsync(_carpeta)).SaveUnencryptedTokenCache(secreto);

        var enDisco = File.ReadAllBytes(Path.Combine(_carpeta, IdentidadCorreoMsal.ArchivoCache));
        Assert.DoesNotContain("token-de-prueba-en-claro", Encoding.UTF8.GetString(enDisco));
        Assert.DoesNotContain("token-de-prueba-en-claro", Encoding.Unicode.GetString(enDisco));
        Assert.NotEqual(secreto.Length, enDisco.Length);
        Assert.Equal(secreto, (await IdentidadCorreoMsal.CrearCacheAsync(_carpeta)).LoadUnencryptedTokenCache());
    }

    [FactSoloWindows("la caché del token se cifra con DPAPI")]
    public async Task TokenSilencioso_SinCuenta_EsNullSinPedirNadaAMicrosoft()
    {
        using var identidad = Identidad();

        Assert.Null(await identidad.TokenSilenciosoAsync(CancellationToken.None));

        Assert.Empty(_msal.Peticiones);
        Assert.Empty(_graph.Peticiones);
    }

    [FactSoloWindows("la caché del token se cifra con DPAPI")]
    public async Task Quitar_BorraLaCacheSinPedirNadaAMicrosoft()
    {
        (await IdentidadCorreoMsal.CrearCacheAsync(_carpeta)).SaveUnencryptedTokenCache(Encoding.UTF8.GetBytes("{}"));
        using var identidad = Identidad();

        await identidad.QuitarAsync(CancellationToken.None);

        Assert.False(File.Exists(Path.Combine(_carpeta, IdentidadCorreoMsal.ArchivoCache)));
        Assert.Empty(_msal.Peticiones);
        Assert.Null(await identidad.TokenSilenciosoAsync(CancellationToken.None));
    }

    [Fact]
    public async Task LeerCuenta_PideMeConElTokenYSeQuedaConMailYDisplayName()
    {
        _graph.Responder(_ => Json("""{"displayName":"Persona Ejemplo","mail":"persona@outlook.com","userPrincipalName":"upn@outlook.com"}"""));

        var cuenta = await IdentidadCorreoMsal.LeerCuentaAsync(new HttpClient(_graph), Token, "msal@outlook.com", CancellationToken.None);

        Assert.Equal(new CuentaCorreo("persona@outlook.com", "Persona Ejemplo"), cuenta);
        var peticion = Assert.Single(_graph.Peticiones);
        Assert.Equal((HttpMethod.Get, IdentidadCorreoMsal.UrlMe, $"Bearer {Token}"),
            (peticion.Method, peticion.RequestUri!.OriginalString, peticion.Headers.Authorization!.ToString()));
        Assert.Null(peticion.Content);
    }

    [Fact]
    public async Task LeerCuenta_SinMail_UsaElUserPrincipalNameYLimpiaInvisiblesYSaltos()
    {
        _graph.Responder(_ => Json("{\"displayName\":\"  Persona\\u202E\\nEjemplo \",\"mail\":null,\"userPrincipalName\":\"upn\\u200B@outlook.com\"}"));

        var cuenta = await IdentidadCorreoMsal.LeerCuentaAsync(new HttpClient(_graph), Token, "msal@outlook.com", CancellationToken.None);

        Assert.Equal(new CuentaCorreo("upn@outlook.com", "Persona Ejemplo"), cuenta);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, """{"error":{"code":"InvalidAuthenticationToken"}}""")]
    [InlineData(HttpStatusCode.InternalServerError, "")]
    [InlineData(HttpStatusCode.OK, "no es json")]
    [InlineData(HttpStatusCode.OK, "[1,2]")]
    public async Task LeerCuenta_SiGraphNoContestaBien_SeQuedaConLaDeMsalYSinNombre(HttpStatusCode codigo, string cuerpo)
    {
        _graph.Responder(_ => new HttpResponseMessage(codigo) { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") });

        var cuenta = await IdentidadCorreoMsal.LeerCuentaAsync(new HttpClient(_graph), Token, "msal@outlook.com", CancellationToken.None);

        Assert.Equal(new CuentaCorreo("msal@outlook.com", null), cuenta);
    }

    [Fact]
    public async Task LeerCuenta_SinRed_SeQuedaConLaDeMsal()
    {
        _graph.Responder((_, _) => throw new HttpRequestException("sin red"));

        var cuenta = await IdentidadCorreoMsal.LeerCuentaAsync(new HttpClient(_graph), Token, "msal@outlook.com", CancellationToken.None);

        Assert.Equal(new CuentaCorreo("msal@outlook.com", null), cuenta);
    }

    private static HttpResponseMessage Json(string cuerpo) => new(HttpStatusCode.OK) { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") };

    /// <summary>Las peticiones de MSAL: se apuntan y fallan, para que ningún test llegue a login.microsoftonline.com.</summary>
    private sealed class FabricaHttpMsal : IMsalHttpClientFactory
    {
        private readonly ManejadorFalso _manejador = new();

        public List<HttpRequestMessage> Peticiones => _manejador.Peticiones;

        public HttpClient GetHttpClient() => new(_manejador, disposeHandler: false);
    }
}
