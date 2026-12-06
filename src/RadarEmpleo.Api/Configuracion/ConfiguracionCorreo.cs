using Microsoft.Extensions.Options;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Api.Configuracion;

/// <summary>
/// Monta el correo (F9) a partir de la sección <c>Correo</c> y comprueba al arrancar que tiene sentido: Microsoft de
/// verdad (<see cref="IdentidadCorreoMsal"/> y <see cref="EnviadorGraph"/>) solo en modo Local y con <c>ClientId</c>; los
/// falsos, solo con la BD y la carpeta del token temporales, como el ejecutor falso de los agentes.
/// </summary>
public static class ConfiguracionCorreo
{
    /// <summary>El <c>HttpClient</c> de <c>POST /me/sendMail</c>.</summary>
    public const string ClienteEnvio = "CorreoGraphEnvio";

    /// <summary>El <c>HttpClient</c> de <c>GET /me</c> al conectar.</summary>
    public const string ClienteCuenta = "CorreoGraphCuenta";

    /// <summary>Lo que se espera a <c>GET /me</c>: si no contesta, la conexión vale igual, sin nombre.</summary>
    public static readonly TimeSpan TiempoCuenta = TimeSpan.FromSeconds(30);

    /// <summary>Tope de <c>Correo:MaximoAdjuntosBytes</c>: en base64 ocupan un tercio más y Graph admite 4 MB por petición.</summary>
    public const int TopeAdjuntosBytes = 3_000_000;

    /// <summary>Tope de <c>Correo:TiempoEnvio</c>.</summary>
    public static readonly TimeSpan TopeTiempoEnvio = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Registra las opciones (en la demo, sin <c>ClientId</c>: el correo queda sin configurar), los dos <c>HttpClient</c>
    /// de Graph (sin redirecciones, cookies ni credenciales), la identidad, el enviador y la conexión.
    /// </summary>
    public static void Registrar(IServiceCollection servicios, IConfiguration configuracion)
    {
        servicios.AddOptions<OpcionesCorreo>()
            .Bind(configuracion.GetSection(OpcionesCorreo.Seccion))
            .PostConfigure<IOptions<OpcionesRadar>>((correo, radar) =>
            {
                if (radar.Value.Modo != ModoEjecucion.Local) correo.ClientId = null;
            });
        servicios.AddSingleton(sp => sp.GetRequiredService<IOptions<OpcionesCorreo>>().Value);

        servicios.AddHttpClient(ClienteEnvio)
            .ConfigurePrimaryHttpMessageHandler(EnviadorGraph.CrearManejador)
            .ConfigureHttpClient((sp, cliente) => cliente.Timeout = sp.GetRequiredService<OpcionesCorreo>().TiempoEnvio);
        servicios.AddHttpClient(ClienteCuenta)
            .ConfigurePrimaryHttpMessageHandler(EnviadorGraph.CrearManejador)
            .ConfigureHttpClient(cliente => cliente.Timeout = TiempoCuenta);

        servicios.AddSingleton(Identidad);
        servicios.AddSingleton(Enviador);
        servicios.AddSingleton<IConexionCorreo, ConexionCorreo>();
    }

    /// <summary>Microsoft de verdad o el falso, según <c>Correo:Proveedor</c>.</summary>
    private static IIdentidadCorreo Identidad(IServiceProvider servicios)
    {
        var opciones = servicios.GetRequiredService<OpcionesCorreo>();
        return opciones.Proveedor == ProveedorCorreo.Falso
            ? new IdentidadCorreoFalsa(servicios.GetRequiredService<IClock>())
            : new IdentidadCorreoMsal(opciones, servicios.GetRequiredService<IHttpClientFactory>().CreateClient(ClienteCuenta),
                servicios.GetRequiredService<ILogger<IdentidadCorreoMsal>>());
    }

    /// <summary>Graph de verdad o el falso, según <c>Correo:Proveedor</c>.</summary>
    private static IEnviadorCorreo Enviador(IServiceProvider servicios)
    {
        var opciones = servicios.GetRequiredService<OpcionesCorreo>();
        return opciones.Proveedor == ProveedorCorreo.Falso
            ? new EnviadorCorreoFalso()
            : new EnviadorGraph(servicios.GetRequiredService<IHttpClientFactory>().CreateClient(ClienteEnvio), opciones.TiempoEnvio,
                opciones.MaximoAdjuntosBytes, servicios.GetRequiredService<ILogger<EnviadorGraph>>());
    }

    /// <summary>
    /// Comprueba la sección <c>Correo</c> al arrancar, antes de abrir la BD: la carpeta del token tiene que ser una ruta
    /// completa del disco (ni relativa, ni de red, ni con una variable sin resolver) y fuera de Curriculum (y de su
    /// <c>radar</c>); el proveedor
    /// falso, solo en modo Local con la BD y la carpeta del token temporales (así nunca deja una cuenta inventada en la
    /// carpeta de verdad); y los topes de los adjuntos y del tiempo de envío, con sentido.
    /// </summary>
    /// <exception cref="InvalidOperationException">La configuración no se admite.</exception>
    public static void ExigirValida(OpcionesCorreo correo, OpcionesRadar radar)
    {
        if (!EsCarpetaDelDisco(correo.CarpetaToken))
            throw new InvalidOperationException("Correo:CarpetaToken tiene que ser la ruta completa de una carpeta del disco (C:\\…), o vacía para la de por defecto.");
        if (radar.EstaEnCurriculum(correo.CarpetaTokenEfectiva()))
            throw new InvalidOperationException("Correo:CarpetaToken no puede ir dentro de la carpeta Curriculum.");

        if (correo.Proveedor == ProveedorCorreo.Falso)
        {
            if (radar.Modo != ModoEjecucion.Local)
                throw new InvalidOperationException("Correo:Proveedor=Falso solo se admite en modo Local.");
            if (!ConfiguracionAgentes.EsTemporal(radar.RutaBaseDatosEfectiva()))
                throw new InvalidOperationException("Correo:Proveedor=Falso solo se admite con una base de datos temporal (bajo %TEMP%): usa --RadarEmpleo:RutaBaseDatos.");
            if (string.IsNullOrWhiteSpace(correo.CarpetaToken)
                || !ConfiguracionAgentes.EsTemporal(Path.Combine(correo.CarpetaTokenEfectiva(), ConexionCorreo.ArchivoCuenta)))
                throw new InvalidOperationException("Correo:Proveedor=Falso solo se admite con una carpeta del token temporal (bajo %TEMP%): usa --Correo:CarpetaToken.");
        }

        if (correo.MaximoAdjuntosBytes is <= 0 or > TopeAdjuntosBytes)
            throw new InvalidOperationException($"Correo:MaximoAdjuntosBytes tiene que estar entre 1 y {TopeAdjuntosBytes}.");
        if (correo.TiempoEnvio < TimeSpan.FromSeconds(1) || correo.TiempoEnvio > TopeTiempoEnvio)
            throw new InvalidOperationException("Correo:TiempoEnvio tiene que estar entre 00:00:01 y 00:05:00.");
    }

    /// <summary>
    /// Si una carpeta de la configuración vale: vacía (la de por defecto) o la ruta completa de una carpeta del disco (ni
    /// relativa, ni de red, ni con una variable sin resolver).
    /// </summary>
    public static bool EsCarpetaDelDisco(string? carpeta)
    {
        if (string.IsNullOrWhiteSpace(carpeta)) return true;
        var ruta = Environment.ExpandEnvironmentVariables(carpeta.Trim());
        return !ruta.Contains('%') && Path.IsPathFullyQualified(ruta) && !ruta.StartsWith(@"\\", StringComparison.Ordinal)
            && !ruta.StartsWith("//", StringComparison.Ordinal);
    }

    /// <summary>
    /// El aviso para el log si el token de verdad (proveedor Graph) va fuera de <c>%LOCALAPPDATA%</c>: se admite, pero lo
    /// normal es dejarlo en la carpeta de por defecto, que solo ve el usuario de Windows. Null si no hay nada que avisar.
    /// </summary>
    public static string? AvisoCarpetaToken(OpcionesCorreo correo)
    {
        if (correo.Proveedor != ProveedorCorreo.Graph) return null;
        var datosLocales = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        var comparacion = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return correo.CarpetaTokenEfectiva().StartsWith(Path.TrimEndingDirectorySeparator(datosLocales) + Path.DirectorySeparatorChar, comparacion)
            ? null
            : "Correo:CarpetaToken está fuera de %LOCALAPPDATA%: el token del correo (cifrado) se guardará ahí.";
    }
}
