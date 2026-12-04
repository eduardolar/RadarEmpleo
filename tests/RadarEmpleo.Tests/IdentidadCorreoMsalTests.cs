using System.Net;
using System.Text;
using System.Text.Json.Nodes;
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
    private const string ClientId = "00000000-0000-0000-0000-000000000001";
    // El inquilino de las cuentas personales de Microsoft.
    private const string Consumidores = "9188040d-6c67-4c5b-b112-36a304b66dad";
    private const string IdPrimera = "00000000-0000-0000-aaaa-000000000001." + Consumidores;
    private const string IdSegunda = "00000000-0000-0000-bbbb-000000000002." + Consumidores;

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-msal-tests-{Guid.NewGuid():N}");
    private readonly ManejadorFalso _graph = new();
    private readonly FabricaHttpMsal _msal = new();

    public void Dispose()
    {
        try { Directory.Delete(_carpeta, recursive: true); } catch (DirectoryNotFoundException) { /* no se llegó a crear */ }
    }

    private IdentidadCorreoMsal Identidad() =>
        new(new OpcionesCorreo { ClientId = ClientId, CarpetaToken = _carpeta }, new HttpClient(_graph),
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

        Assert.Null(await identidad.TokenSilenciosoAsync(IdPrimera, CancellationToken.None));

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
        Assert.Null(await identidad.TokenSilenciosoAsync(IdPrimera, CancellationToken.None));
    }

    [FactSoloWindows("la caché del token se cifra con DPAPI")]
    public async Task ConDosCuentasEnLaCache_DaElTokenDeLaPedidaYAlConectarSeQuedaSoloConEsa()
    {
        (await IdentidadCorreoMsal.CrearCacheAsync(_carpeta)).SaveUnencryptedTokenCache(Encoding.UTF8.GetBytes(CacheConDosCuentas()));
        // El descubrimiento de la instancia (GET) sin respuesta útil: MSAL usa lo que ya sabe de login.microsoftonline.com.
        _msal.Manejador.Responder(async (peticion, cancelacion) => peticion.Method == HttpMethod.Get
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : RenovarDeMentira(await peticion.Content!.ReadAsStringAsync(cancelacion)));
        using var identidad = Identidad();

        Assert.Equal(("token-segunda", "token-primera"), (await identidad.TokenSilenciosoAsync(IdSegunda, CancellationToken.None),
            await identidad.TokenSilenciosoAsync(IdPrimera, CancellationToken.None)));
        Assert.Null(await identidad.TokenSilenciosoAsync("otra." + Consumidores, CancellationToken.None));

        await identidad.QuedarseSoloConAsync(IdSegunda, CancellationToken.None);

        Assert.Equal("token-segunda", await identidad.TokenSilenciosoAsync(IdSegunda, CancellationToken.None));
        Assert.Null(await identidad.TokenSilenciosoAsync(IdPrimera, CancellationToken.None));
        // Todo contra el manejador falso, y solo dos renovaciones (la primera vuelta): la segunda vez sale de la caché.
        Assert.All(_msal.Peticiones, peticion => Assert.Equal("login.microsoftonline.com", peticion.RequestUri!.Host));
        Assert.Equal(2, _msal.Peticiones.Count(peticion => peticion.Method == HttpMethod.Post));
    }

    [FactSoloWindows("la caché del token se cifra con DPAPI")]
    public async Task Conectar_EmpiezaQuitandoLasCuentasQueHubieraEnLaCache()
    {
        (await IdentidadCorreoMsal.CrearCacheAsync(_carpeta)).SaveUnencryptedTokenCache(Encoding.UTF8.GetBytes(CacheConDosCuentas()));
        // Microsoft (de mentira) no da el código: el intento falla, pero las cuentas de antes ya se han quitado.
        _msal.Manejador.Responder(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"error":"invalid_request","error_description":"prueba"}""", Encoding.UTF8, "application/json")
        });
        using var identidad = Identidad();

        var error = await Assert.ThrowsAsync<ConexionCorreoException>(() => identidad.ConectarAsync(_ => Task.CompletedTask, CancellationToken.None));

        Assert.Equal(IdentidadCorreoMsal.MotivoSinRespuesta, error.Message);
        Assert.Null(await identidad.TokenSilenciosoAsync(IdPrimera, CancellationToken.None));
        Assert.Null(await identidad.TokenSilenciosoAsync(IdSegunda, CancellationToken.None));
        Assert.All(_msal.Peticiones, peticion => Assert.Equal("login.microsoftonline.com", peticion.RequestUri!.Host));
    }

    /// <summary>El servidor de tokens de mentira: renueva con el token de la cuenta cuyo token de refresco llega.</summary>
    private static HttpResponseMessage RenovarDeMentira(string formulario)
    {
        var refresco = System.Web.HttpUtility.ParseQueryString(formulario)["refresh_token"]!;
        var nombre = refresco["refresco-".Length..];
        var id = nombre == "primera" ? IdPrimera : IdSegunda;
        var infoCliente = Convert.ToBase64String(Encoding.UTF8.GetBytes(
            new JsonObject { ["uid"] = id.Split('.')[0], ["utid"] = Consumidores }.ToJsonString())).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return Json(new JsonObject
        {
            ["token_type"] = "Bearer", ["scope"] = "Mail.Send User.Read", ["expires_in"] = 3600, ["ext_expires_in"] = 3600,
            ["access_token"] = $"token-{nombre}", ["refresh_token"] = refresco, ["client_info"] = infoCliente
        }.ToJsonString());
    }

    [FactSoloWindows("un archivo abierto sin compartir solo impide borrarlo en Windows")]
    public async Task Quitar_SiLaCacheEstaBloqueada_LoDiceConUnMensajeClaro()
    {
        (await IdentidadCorreoMsal.CrearCacheAsync(_carpeta)).SaveUnencryptedTokenCache(Encoding.UTF8.GetBytes("{}"));
        using var identidad = Identidad();
        using var bloqueo = new FileStream(Path.Combine(_carpeta, IdentidadCorreoMsal.ArchivoCache), FileMode.Open, FileAccess.Read, FileShare.None);

        var error = await Assert.ThrowsAsync<ConexionCorreoException>(() => identidad.QuitarAsync(CancellationToken.None));

        Assert.Equal(IdentidadCorreoMsal.MotivoCacheNoBorrada, error.Message);
    }

    [FactFueraDeWindows("en Windows la caché sí se abre")]
    public async Task Quitar_FueraDeWindows_BorraLaCacheAunqueNoLaPuedaAbrir()
    {
        Directory.CreateDirectory(_carpeta);
        File.WriteAllText(Path.Combine(_carpeta, IdentidadCorreoMsal.ArchivoCache), "caché de antes");
        using var identidad = Identidad();

        await identidad.QuitarAsync(CancellationToken.None);

        Assert.Empty(Directory.GetFileSystemEntries(_carpeta));
        Assert.Empty(_msal.Peticiones);
        Assert.Equal(IdentidadCorreoMsal.MotivoSoloWindows,
            (await Assert.ThrowsAsync<ConexionCorreoException>(() => identidad.TokenSilenciosoAsync(IdPrimera, CancellationToken.None))).Message);
    }

    [Fact]
    public async Task LeerCuenta_PideMeConElTokenYSeQuedaConMailYDisplayName()
    {
        _graph.Responder(_ => Json("""{"displayName":"Persona Ejemplo","mail":"persona@outlook.example","userPrincipalName":"upn@outlook.example"}"""));

        var cuenta = await IdentidadCorreoMsal.LeerCuentaAsync(new HttpClient(_graph), Token, "msal@outlook.example", "uid.tid", CancellationToken.None);

        Assert.Equal(new CuentaCorreo("persona@outlook.example", "Persona Ejemplo", "uid.tid"), cuenta);
        var peticion = Assert.Single(_graph.Peticiones);
        Assert.Equal((HttpMethod.Get, IdentidadCorreoMsal.UrlMe, $"Bearer {Token}"),
            (peticion.Method, peticion.RequestUri!.OriginalString, peticion.Headers.Authorization!.ToString()));
        Assert.Null(peticion.Content);
    }

    [Fact]
    public async Task LeerCuenta_SinMail_UsaElUserPrincipalNameYLimpiaInvisiblesYSaltos()
    {
        _graph.Responder(_ => Json("{\"displayName\":\"  Persona\\u202E\\nEjemplo \",\"mail\":null,\"userPrincipalName\":\"upn\\u200B@outlook.example\"}"));

        var cuenta = await IdentidadCorreoMsal.LeerCuentaAsync(new HttpClient(_graph), Token, "msal@outlook.example", "uid.tid", CancellationToken.None);

        Assert.Equal(new CuentaCorreo("upn@outlook.example", "Persona Ejemplo", "uid.tid"), cuenta);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, """{"error":{"code":"InvalidAuthenticationToken"}}""")]
    [InlineData(HttpStatusCode.InternalServerError, "")]
    [InlineData(HttpStatusCode.OK, "no es json")]
    [InlineData(HttpStatusCode.OK, "[1,2]")]
    public async Task LeerCuenta_SiGraphNoContestaBien_SeQuedaConLaDeMsalYSinNombre(HttpStatusCode codigo, string cuerpo)
    {
        _graph.Responder(_ => new HttpResponseMessage(codigo) { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") });

        var cuenta = await IdentidadCorreoMsal.LeerCuentaAsync(new HttpClient(_graph), Token, "msal@outlook.example", "uid.tid", CancellationToken.None);

        Assert.Equal(new CuentaCorreo("msal@outlook.example", null, "uid.tid"), cuenta);
    }

    [Fact]
    public async Task LeerCuenta_SinRed_SeQuedaConLaDeMsal()
    {
        _graph.Responder((_, _) => throw new HttpRequestException("sin red"));

        var cuenta = await IdentidadCorreoMsal.LeerCuentaAsync(new HttpClient(_graph), Token, "msal@outlook.example", "uid.tid", CancellationToken.None);

        Assert.Equal(new CuentaCorreo("msal@outlook.example", null, "uid.tid"), cuenta);
    }

    private static HttpResponseMessage Json(string cuerpo) => new(HttpStatusCode.OK) { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") };

    /// <summary>
    /// Una caché de MSAL (formato JSON) con dos cuentas personales, cada una con su token de refresco y sin token de
    /// acceso: la primera vez, MSAL renueva con el de la cuenta pedida.
    /// </summary>
    private static string CacheConDosCuentas()
    {
        var cuentas = new JsonObject();
        var refrescos = new JsonObject();
        foreach (var (id, nombre) in new[] { (IdPrimera, "primera"), (IdSegunda, "segunda") })
        {
            var local = id.Split('.')[0];
            cuentas[$"{id}-login.microsoftonline.com-{Consumidores}"] = new JsonObject
            {
                ["home_account_id"] = id, ["environment"] = "login.microsoftonline.com", ["realm"] = Consumidores,
                ["local_account_id"] = local, ["username"] = $"{nombre}@outlook.example", ["authority_type"] = "MSSTS"
            };
            refrescos[$"{id}-login.microsoftonline.com-refreshtoken-{ClientId}--"] = new JsonObject
            {
                ["home_account_id"] = id, ["environment"] = "login.microsoftonline.com", ["client_id"] = ClientId,
                ["credential_type"] = "RefreshToken", ["secret"] = $"refresco-{nombre}"
            };
        }
        return new JsonObject
        {
            ["Account"] = cuentas, ["AccessToken"] = new JsonObject(), ["RefreshToken"] = refrescos, ["IdToken"] = new JsonObject(), ["AppMetadata"] = new JsonObject()
        }.ToJsonString();
    }

    /// <summary>Las peticiones de MSAL: se apuntan y las contesta el test (o fallan), para que ninguna llegue a login.microsoftonline.com.</summary>
    private sealed class FabricaHttpMsal : IMsalHttpClientFactory
    {
        public ManejadorFalso Manejador { get; } = new();

        public List<HttpRequestMessage> Peticiones => Manejador.Peticiones;

        public HttpClient GetHttpClient() => new(Manejador, disposeHandler: false);
    }
}
