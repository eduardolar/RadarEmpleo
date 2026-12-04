using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Correo;

/// <summary>
/// Microsoft de verdad, con MSAL: cliente público (sin secreto) con el flujo de código de dispositivo, cuentas
/// personales y los permisos delegados <see cref="OpcionesCorreo.Permisos"/>. La caché del token la guarda
/// <see cref="MsalCacheHelper"/> en <c>msal.cache</c> de <see cref="OpcionesCorreo.CarpetaToken"/>, cifrada con DPAPI
/// (usuario actual) y con bloqueo entre procesos. Solo en Windows: en otro sistema no se abre la caché, para no dejar
/// nunca el token sin cifrar. MSAL no escribe nada en el log (no se le da ninguno) y aquí nunca se escriben el token ni
/// el código.
/// </summary>
/// <param name="graph">Para <c>GET /me</c> al conectar (el nombre y la dirección de la cuenta).</param>
/// <param name="httpMsal">Para los tests: las peticiones de MSAL; por defecto, las suyas.</param>
public sealed class IdentidadCorreoMsal(OpcionesCorreo opciones, HttpClient graph, ILogger<IdentidadCorreoMsal> log,
    IMsalHttpClientFactory? httpMsal = null) : IIdentidadCorreo, IDisposable
{
    public const string ArchivoCache = ConexionCorreo.ArchivoCacheMsal;
    public const string UrlMe = "https://graph.microsoft.com/v1.0/me?$select=displayName,mail,userPrincipalName";

    public const string MotivoCodigoCaducado = "El código ha caducado sin usarse. Vuelve a conectar y escríbelo antes de 15 minutos.";
    public const string MotivoDenegado = "No se ha dado permiso a RadarEmpleo en la web de Microsoft.";
    public const string MotivoSinRespuesta = "Microsoft no ha contestado. Comprueba la conexión a internet y vuelve a intentarlo.";
    public const string MotivoCacheIlegible = "No se ha podido abrir la caché cifrada del correo.";
    public const string MotivoSoloWindows = "El correo solo funciona en Windows: la caché del token se cifra con DPAPI.";
    public const string MotivoCacheNoBorrada = "No se ha podido borrar la caché del correo (puede que otro programa la tenga abierta). Vuelve a intentarlo.";

    private readonly SemaphoreSlim _inicio = new(1, 1);
    private IPublicClientApplication? _app;
    private MsalCacheHelper? _cache;

    /// <summary>La caché de MSAL en <paramref name="carpeta"/>, que crea si no existe. En Windows cifra con DPAPI.</summary>
    public static async Task<MsalCacheHelper> CrearCacheAsync(string carpeta)
    {
        Directory.CreateDirectory(carpeta);
        return await MsalCacheHelper.CreateAsync(new StorageCreationPropertiesBuilder(ArchivoCache, carpeta).Build());
    }

    public async Task<CuentaCorreo> ConectarAsync(Func<CodigoDispositivo, Task> alTenerCodigo, CancellationToken cancelacion)
    {
        var app = await AppAsync(cancelacion);
        // Se empieza de cero: ni una cuenta de antes ni el token de un intento cancelado se quedan en la caché.
        foreach (var anterior in await app.GetAccountsAsync()) await app.RemoveAsync(anterior);
        AuthenticationResult resultado;
        try
        {
            resultado = await app.AcquireTokenWithDeviceCode(OpcionesCorreo.Permisos,
                    codigo => alTenerCodigo(new CodigoDispositivo(codigo.UserCode, codigo.VerificationUrl, codigo.ExpiresOn)))
                .ExecuteAsync(cancelacion);
        }
        catch (MsalServiceException error) when (error.ErrorCode is "code_expired" or "expired_token")
        {
            throw new ConexionCorreoException(MotivoCodigoCaducado);
        }
        catch (MsalServiceException error) when (error.ErrorCode is "authorization_declined" or "access_denied")
        {
            throw new ConexionCorreoException(MotivoDenegado);
        }
        catch (Exception error) when (error is MsalException or HttpRequestException)
        {
            log.LogWarning("MSAL no ha podido conectar el correo ({Codigo}).", (error as MsalException)?.ErrorCode ?? error.GetType().Name);
            throw new ConexionCorreoException(MotivoSinRespuesta);
        }
        var id = resultado.Account.HomeAccountId.Identifier;
        await QuedarseSoloConAsync(id, cancelacion);
        return await LeerCuentaAsync(graph, resultado.AccessToken, resultado.Account.Username, id, cancelacion);
    }

    /// <summary>Quita de la caché todas las cuentas menos <paramref name="idCuenta"/> (las de conexiones anteriores).</summary>
    public async Task QuedarseSoloConAsync(string idCuenta, CancellationToken cancelacion)
    {
        var app = await AppAsync(cancelacion);
        foreach (var cuenta in await app.GetAccountsAsync())
            if (cuenta.HomeAccountId.Identifier != idCuenta) await app.RemoveAsync(cuenta);
    }

    public async Task<string?> TokenSilenciosoAsync(string idCuenta, CancellationToken cancelacion)
    {
        var app = await AppAsync(cancelacion);
        var cuenta = await app.GetAccountAsync(idCuenta);
        if (cuenta is null) return null;
        try
        {
            return (await app.AcquireTokenSilent(OpcionesCorreo.Permisos, cuenta).ExecuteAsync(cancelacion)).AccessToken;
        }
        catch (MsalUiRequiredException)
        {
            return null;
        }
        catch (Exception error) when (error is MsalException or HttpRequestException)
        {
            log.LogWarning("MSAL no ha podido renovar el token del correo ({Codigo}).", (error as MsalException)?.ErrorCode ?? error.GetType().Name);
            throw new ConexionCorreoException(MotivoSinRespuesta);
        }
    }

    /// <summary>
    /// Quita las cuentas de MSAL y borra <c>msal.cache</c>. Si la caché no se puede abrir (fuera de Windows, DPAPI de otro
    /// usuario), se borra el archivo igual.
    /// </summary>
    /// <exception cref="ConexionCorreoException">El archivo no se puede borrar.</exception>
    public async Task QuitarAsync(CancellationToken cancelacion)
    {
        try
        {
            var app = await AppAsync(cancelacion);
            foreach (var cuenta in await app.GetAccountsAsync()) await app.RemoveAsync(cuenta);
        }
        catch (ConexionCorreoException)
        {
            // Sin caché que abrir no hay cuentas que quitar: basta con borrar el archivo.
        }
        try
        {
            var archivo = Path.Combine(opciones.CarpetaTokenEfectiva(), ArchivoCache);
            if (File.Exists(archivo)) File.Delete(archivo);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.LogError("No se ha podido borrar {Archivo} ({Tipo}).", ArchivoCache, error.GetType().Name);
            throw new ConexionCorreoException(MotivoCacheNoBorrada);
        }
    }

    /// <summary>
    /// La dirección y el nombre de la cuenta con <c>GET /me</c>. Si Graph no contesta bien, la conexión vale igual: se
    /// queda con <paramref name="direccionMsal"/> y sin nombre. Ambos, sin invisibles ni saltos y recortados.
    /// </summary>
    public static async Task<CuentaCorreo> LeerCuentaAsync(HttpClient graph, string token, string direccionMsal, string idCuenta,
        CancellationToken cancelacion)
    {
        string? direccion = null, nombre = null;
        try
        {
            using var peticion = new HttpRequestMessage(HttpMethod.Get, UrlMe);
            peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var respuesta = await graph.SendAsync(peticion, cancelacion);
            if (respuesta.IsSuccessStatusCode)
            {
                using var json = await JsonDocument.ParseAsync(await respuesta.Content.ReadAsStreamAsync(cancelacion), cancellationToken: cancelacion);
                direccion = Texto(json.RootElement, "mail") ?? Texto(json.RootElement, "userPrincipalName");
                nombre = Texto(json.RootElement, "displayName");
            }
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or InvalidOperationException
            || (error is OperationCanceledException && !cancelacion.IsCancellationRequested))
        {
            // Sin nombre: la plantilla del correo lo pedirá a mano.
        }
        return new CuentaCorreo(direccion ?? Limpiar(direccionMsal, 254) ?? direccionMsal, nombre, idCuenta);
    }

    private static string? Texto(JsonElement json, string propiedad) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(propiedad, out var valor) && valor.ValueKind == JsonValueKind.String
            ? Limpiar(valor.GetString()!, propiedad == "displayName" ? 100 : 254)
            : null;

    private static string? Limpiar(string texto, int largo)
    {
        var limpio = Textos.Recortar(Textos.QuitarInvisibles(texto).ReplaceLineEndings(" ").Replace('\t', ' ').Trim(), largo).Trim();
        return limpio.Length == 0 ? null : limpio;
    }

    /// <summary>La aplicación de MSAL con su caché, que se crean la primera vez que hacen falta.</summary>
    private async Task<IPublicClientApplication> AppAsync(CancellationToken cancelacion)
    {
        if (!OperatingSystem.IsWindows()) throw new ConexionCorreoException(MotivoSoloWindows);
        await _inicio.WaitAsync(cancelacion);
        try
        {
            if (_app is not null) return _app;
            var constructor = PublicClientApplicationBuilder.Create(opciones.ClientId!.Trim())
                .WithAuthority(opciones.Autoridad)
                .WithDefaultRedirectUri();
            if (httpMsal is not null) constructor = constructor.WithHttpClientFactory(httpMsal);
            var app = constructor.Build();
            _cache = await CrearCacheAsync(opciones.CarpetaTokenEfectiva());
            _cache.RegisterCache(app.UserTokenCache);
            return _app = app;
        }
        catch (Exception error) when (error is MsalException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            log.LogError("No se ha podido abrir la caché del correo ({Tipo}).", error.GetType().Name);
            throw new ConexionCorreoException(MotivoCacheIlegible);
        }
        finally
        {
            _inicio.Release();
        }
    }

    public void Dispose()
    {
        if (_app is not null) _cache?.UnregisterCache(_app.UserTokenCache);
        _inicio.Dispose();
    }
}
