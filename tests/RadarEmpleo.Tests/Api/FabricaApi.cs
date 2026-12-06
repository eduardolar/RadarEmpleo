using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Services.Avisos;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// Arranca la API real en memoria (<see cref="WebApplicationFactory{TEntryPoint}"/>) con una base de
/// datos SQLite en un archivo temporal propio, de modo que también se prueba que las migraciones se
/// aplican al arrancar, y con una carpeta Curriculum temporal propia (con el registro, el perfil y un CV
/// inventados) o la que diga el test. Así los tests nunca tocan la carpeta real, aunque exista un
/// appsettings.Local.json. Al terminar borra la BD y, si es suya, la carpeta.
/// </summary>
public sealed class FabricaApi : WebApplicationFactory<Program>
{
    private readonly string _rutaBd = Path.Combine(Path.GetTempPath(), $"radar-tests-{Guid.NewGuid():N}.db");
    private readonly string _carpetaDatos = Path.Combine(Path.GetTempPath(), $"radar-tests-datos-{Guid.NewGuid():N}");
    private readonly string _modo;
    private readonly bool _carpetaPropia;
    private readonly CanalPeticion? _canal;
    private readonly bool _agentes;
    private readonly IReadOnlyDictionary<string, string?> _configuracion;
    private readonly Action<IServiceCollection>? _servicios;
    private readonly bool _movilVinculado;
    private readonly Lock _cerrojoToken = new();
    private string? _tokenMovil;

    /// <summary>Opciones JSON como las de la API (camelCase y enums como texto).</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>
    /// Carpeta Curriculum de este test: la temporal con los datos inventados (se puede vaciar o borrar para
    /// probar los 409) o la que se pasó al constructor.
    /// </summary>
    public string CarpetaCurriculum { get; }

    /// <summary>La BD temporal de este test (para mirar sus bytes).</summary>
    public string RutaBaseDatos => _rutaBd;

    /// <summary>Carpeta de las copias del perfil de este test (dentro de la de datos temporal: se borra al terminar).</summary>
    public string CarpetaCopiasPerfil => Path.Combine(_carpetaDatos, "copias-perfil");

    /// <summary>El <c>Correo:ClientId</c> de los tests (con <c>""</c> en la configuración, el correo queda sin configurar).</summary>
    public const string ClientIdDePrueba = "cliente-de-prueba";

    /// <summary>Carpeta del token y de <c>cuenta.json</c> del correo (dentro de la de datos temporal: se borra al terminar).</summary>
    public string CarpetaToken => Path.Combine(_carpetaDatos, "correo");

    /// <summary>El Microsoft falso de la conexión del correo (solo en modo Local).</summary>
    public IdentidadCorreoFalsa IdentidadCorreo => (IdentidadCorreoFalsa)Services.GetRequiredService<IIdentidadCorreo>();

    /// <summary>El Graph falso del envío de correos (solo en modo Local).</summary>
    public EnviadorCorreoFalso EnviadorCorreo => (EnviadorCorreoFalso)Services.GetRequiredService<IEnviadorCorreo>();

    /// <summary>El emisor falso de los avisos al móvil (solo en modo Local).</summary>
    public EmisorAvisosFalso EmisorAvisos => (EmisorAvisosFalso)Services.GetRequiredService<IEmisorAvisos>();

    /// <summary>Carpeta con los datos inventados que acompañan a los tests.</summary>
    public static string CarpetaDatosEjemplo => Path.Combine(AppContext.BaseDirectory, "datos-ejemplo");

    /// <summary>Ruta del registro inventado que acompaña a los tests.</summary>
    public static string RutaRegistroEjemplo => Path.Combine(CarpetaDatosEjemplo, "registro-ejemplo.md");

    /// <summary>Ruta del perfil inventado que acompaña a los tests.</summary>
    public static string RutaPerfilEjemplo => Path.Combine(CarpetaDatosEjemplo, "perfil-ejemplo.md");

    /// <param name="modo">Modo de la API (Local o Demo).</param>
    /// <param name="carpetaCurriculum">Null para una carpeta temporal con los datos inventados (en la demo, la siembra
    /// la propia API al arrancar); "" para arrancar sin carpeta; cualquier otra ruta se usa tal cual (y no se crea ni se
    /// borra).</param>
    /// <param name="canal">Por qué endpoint llegan las peticiones (el PC o el móvil). En memoria no hay Kestrel: lo dice
    /// un <see cref="IClasificadorCanal"/> de prueba. Null deja el de verdad (para los tests con Kestrel real).</param>
    /// <param name="agentes">Agentes:Habilitado. Siempre con el ejecutor falso: nunca se lanza Claude.</param>
    /// <param name="configuracion">Claves de configuración de más (pisan a las de por defecto).</param>
    /// <param name="servicios">Registros de más (por ejemplo, el <c>ManejadorDePrueba</c>).</param>
    /// <param name="movilVinculado">En modo Local y con un canal que no es el Local: true para que los clientes de
    /// <see cref="WebApplicationFactory{TEntryPoint}.CreateClient()"/> lleven el token de un móvil vinculado
    /// (<see cref="TokenMovil"/>), como el móvil de verdad; false para probar el 401 sin token.</param>
    public FabricaApi(string modo = "Local", string? carpetaCurriculum = null, CanalPeticion? canal = CanalPeticion.Local,
        bool agentes = false, IReadOnlyDictionary<string, string?>? configuracion = null, Action<IServiceCollection>? servicios = null,
        bool movilVinculado = true)
    {
        _movilVinculado = movilVinculado;
        _modo = modo;
        _canal = canal;
        _agentes = agentes;
        _configuracion = configuracion ?? new Dictionary<string, string?>();
        _servicios = servicios;
        _carpetaPropia = carpetaCurriculum is null;
        CarpetaCurriculum = carpetaCurriculum ?? Path.Combine(Path.GetTempPath(), $"radar-tests-curriculum-{Guid.NewGuid():N}");
        // En la demo, la carpeta propia no se crea: la siembra la propia API al arrancar (PreparadorCarpetaDemo).
        if (_carpetaPropia && modo == "Local") CopiarDatosEjemplo(CarpetaCurriculum);
    }

    /// <summary>
    /// Deja en <paramref name="carpeta"/> una Curriculum de mentira: el registro y el perfil con sus
    /// nombres reales y las carpetas <c>Candidaturas\</c> y <c>rastreos\</c> de los datos de ejemplo.
    /// </summary>
    public static void CopiarDatosEjemplo(string carpeta)
    {
        Directory.CreateDirectory(carpeta);
        var registro = Path.Combine(carpeta, RutasCurriculum.ArchivoRegistro);
        File.Copy(RutaRegistroEjemplo, registro);
        // La copia conserva la fecha del archivo del repositorio, y de ella sale el año de los «DD/MM».
        File.SetLastWriteTimeUtc(registro, DateTime.UtcNow);
        File.Copy(RutaPerfilEjemplo, Path.Combine(carpeta, RutasCurriculum.ArchivoPerfil));
        CopiarCarpeta(RutasCurriculum.CarpetaCandidaturas, carpeta);
        CopiarCarpeta(RutasCurriculum.CarpetaInformesRastreo, carpeta);
    }

    private static void CopiarCarpeta(string nombre, string carpeta)
    {
        var origen = Path.Combine(CarpetaDatosEjemplo, nombre);
        foreach (var archivo in Directory.GetFiles(origen, "*", SearchOption.AllDirectories))
        {
            var destino = Path.Combine(carpeta, nombre, Path.GetRelativePath(origen, archivo));
            Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
            File.Copy(archivo, destino);
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // La demo solo arranca en Production; en Local, Development, como con «dotnet run».
        builder.UseEnvironment(_modo == "Local" ? "Development" : "Production");
        // Sin la web aunque compilar-web.ps1 haya dejado un wwwroot en el proyecto: los tests que la quieren ponen la suya.
        // UseWebRoot crea la carpeta vacía (sin index.html, la API no sirve nada). En Development, además, la API mezclaría
        // los «static web assets» del build (el wwwroot del proyecto) con la carpeta de cada test: con un manifiesto que no
        // existe, el SDK los deja apagados.
        builder.UseWebRoot(Path.Combine(_carpetaDatos, "sin-web"));
        builder.UseSetting(WebHostDefaults.StaticWebAssetsKey, Path.Combine(_carpetaDatos, "sin-static-web-assets.json"));
        var configuracion = new Dictionary<string, string?>
        {
            ["RadarEmpleo:RutaBaseDatos"] = _rutaBd,
            ["RadarEmpleo:CarpetaCurriculum"] = CarpetaCurriculum,
            ["RadarEmpleo:Modo"] = _modo,
            ["Agentes:Habilitado"] = _agentes ? "true" : "false",
            // El falso solo vale en modo Local; en la demo, un Cli que no puede lanzar nada (la ruta no existe).
            ["Agentes:Ejecutor"] = _modo == "Local" ? "Falso" : "Cli",
            ["Agentes:RutaClaude"] = Path.Combine(_carpetaDatos, "no-existe", "claude.exe"),
            ["Agentes:CarpetaDatos"] = _carpetaDatos,
            // Sin esto irían junto a la BD temporal, a «%TEMP%\copias\perfil», compartida por todos los tests.
            ["RadarEmpleo:CarpetaCopiasPerfil"] = CarpetaCopiasPerfil,
            // El correo, siempre con Microsoft y Graph falsos y la carpeta del token temporal: ningún test sale a la red
            // ni toca la cuenta de verdad, aunque haya un appsettings.Local.json con ClientId. En la demo no hay falsos
            // (ni ClientId: el correo queda sin configurar).
            ["Correo:ClientId"] = ClientIdDePrueba,
            ["Correo:Proveedor"] = _modo == "Local" ? "Falso" : "Graph",
            ["Correo:CarpetaToken"] = CarpetaToken,
            // Los avisos, siempre con el emisor falso y las claves en la carpeta temporal: ningún test manda un aviso de
            // verdad ni toca la carpeta de las claves de verdad.
            ["Avisos:Proveedor"] = _modo == "Local" ? "Falso" : "WebPush",
            ["Avisos:CarpetaClaves"] = Path.Combine(_carpetaDatos, "avisos")
        };
        // La demo solo arranca con el endpoint «Publico»: los de appsettings.json se apagan dejándolos vacíos, como al desplegar.
        if (_modo != "Local")
        {
            configuracion["Kestrel:Endpoints:Local:Url"] = "";
            configuracion["Kestrel:Endpoints:Remoto:Url"] = "";
            // En memoria no se escucha, pero la demo exige su endpoint.
            configuracion["Kestrel:Endpoints:Publico:Url"] = "http://127.0.0.1:0";
        }
        foreach (var (clave, valor) in _configuracion) configuracion[clave] = valor;
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuracion));
        builder.ConfigureTestServices(servicios =>
        {
            if (_canal is { } canal)
            {
                servicios.RemoveAll<IClasificadorCanal>();
                servicios.AddSingleton<IClasificadorCanal>(new ClasificadorFijo(canal));
            }
            _servicios?.Invoke(servicios);
        });
    }

    /// <summary>
    /// El token de un móvil vinculado de esta API (lo crea la primera vez, directamente en la BD y solo con su hash, como
    /// <c>DispositivosMovilService</c>): para las peticiones por el remoto, que sin él dan 401.
    /// </summary>
    public string TokenMovil
    {
        get
        {
            lock (_cerrojoToken)
            {
                if (_tokenMovil is not null) return _tokenMovil;
                var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(ReglasMovil.BytesSecreto));
                using var db = Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext();
                db.DispositivosMovil.Add(new DispositivoMovil { Nombre = "Móvil de los tests", HashToken = ReglasMovil.Hash(token), FechaAlta = DateTime.UtcNow });
                db.SaveChanges();
                return _tokenMovil = token;
            }
        }
    }

    /// <summary>Por un canal que no es el Local (en modo Local), los clientes llevan el token del móvil si <c>movilVinculado</c>.</summary>
    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        if (_movilVinculado && _modo == "Local" && _canal is { } canal && canal != CanalPeticion.Local)
            client.DefaultRequestHeaders.Add(TokenMovilMiddleware.Cabecera, TokenMovil);
    }

    /// <summary>Clasificador de prueba: todas las peticiones llegan por el mismo canal.</summary>
    private sealed class ClasificadorFijo(CanalPeticion canal) : IClasificadorCanal
    {
        public CanalPeticion Canal(Microsoft.AspNetCore.Http.HttpContext http) => canal;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        // También la exclusión de la cola de agentes («<bd>.agentes.lock»), que la API deja al cerrarse.
        foreach (var archivo in new[] { _rutaBd, _rutaBd + "-shm", _rutaBd + "-wal", _rutaBd + ".agentes.lock" })
        {
            try { File.Delete(archivo); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* temporal: si sigue abierto, ya lo limpiará el barrido */ }
        }
        // Cada carpeta por su lado: si una sigue abierta, la otra se borra igual.
        if (_carpetaPropia) BorrarCarpeta(CarpetaCurriculum);
        BorrarCarpeta(_carpetaDatos);
    }

    private static void BorrarCarpeta(string carpeta)
    {
        try { if (Directory.Exists(carpeta)) Directory.Delete(carpeta, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* temporal: si sigue abierto, ya lo limpiará el barrido */ }
    }
}
