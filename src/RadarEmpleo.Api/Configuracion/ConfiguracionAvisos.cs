using Microsoft.Extensions.Options;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Avisos;
using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Api.Configuracion;

/// <summary>
/// Monta los avisos al móvil (F12) a partir de la sección <c>Avisos</c>: el emisor (Web Push de verdad o el falso), el
/// servicio y el resumen diario. En la demo, todo apagado: ni emisor, ni claves, ni resumen.
/// </summary>
public static class ConfiguracionAvisos
{
    /// <summary>El <c>HttpClient</c> de los avisos.</summary>
    public const string Cliente = "AvisosWebPush";

    /// <summary>Lo que se espera al servicio de avisos.</summary>
    public static readonly TimeSpan TiempoEnvio = TimeSpan.FromSeconds(30);

    public static void Registrar(IServiceCollection servicios, IConfiguration configuracion)
    {
        servicios.Configure<OpcionesAvisos>(configuracion.GetSection(OpcionesAvisos.Seccion));
        servicios.AddSingleton(sp => sp.GetRequiredService<IOptions<OpcionesAvisos>>().Value);
        // Sin redirecciones, cookies ni credenciales, como el de Graph.
        servicios.AddHttpClient(Cliente)
            .ConfigurePrimaryHttpMessageHandler(EnviadorGraph.CrearManejador)
            .ConfigureHttpClient(cliente => cliente.Timeout = TiempoEnvio);
        servicios.AddSingleton(Emisor);
        servicios.AddSingleton<AvisosService>();
        servicios.AddSingleton<IHostedService>(sp =>
            ConfiguracionDemo.EsDemo(sp) ? new SinResumen() : ActivatorUtilities.CreateInstance<ResumenDiarioAvisos>(sp));
    }

    /// <summary>En la demo, el apagado; en Local, Web Push de verdad o el falso, según <c>Avisos:Proveedor</c>.</summary>
    private static IEmisorAvisos Emisor(IServiceProvider servicios)
    {
        if (ConfiguracionDemo.EsDemo(servicios)) return new EmisorAvisosApagado();
        var opciones = servicios.GetRequiredService<OpcionesAvisos>();
        return opciones.Proveedor == ProveedorAvisos.Falso
            ? new EmisorAvisosFalso()
            : new EmisorAvisosWebPush(servicios.GetRequiredService<IHttpClientFactory>().CreateClient(Cliente),
                new ClavesVapid(opciones.CarpetaClavesEfectiva()), opciones, servicios.GetRequiredService<ILogger<EmisorAvisosWebPush>>());
    }

    /// <summary>
    /// Comprueba la sección <c>Avisos</c> al arrancar: la carpeta de las claves, ruta completa del disco y fuera de
    /// Curriculum; el contacto, <c>mailto:</c> o <c>https:</c>; y el proveedor falso, solo en Local con la BD y la carpeta de
    /// las claves temporales.
    /// </summary>
    /// <exception cref="InvalidOperationException">La configuración no se admite.</exception>
    public static void ExigirValida(OpcionesAvisos avisos, OpcionesRadar radar)
    {
        if (!ConfiguracionCorreo.EsCarpetaDelDisco(avisos.CarpetaClaves))
            throw new InvalidOperationException("Avisos:CarpetaClaves tiene que ser la ruta completa de una carpeta del disco (C:\\…), o vacía para la de por defecto.");
        if (radar.EstaEnCurriculum(avisos.CarpetaClavesEfectiva()))
            throw new InvalidOperationException("Avisos:CarpetaClaves no puede ir dentro de la carpeta Curriculum.");
        if (!string.IsNullOrWhiteSpace(avisos.Contacto)
            && !(Uri.TryCreate(avisos.Contacto, UriKind.Absolute, out var contacto) && contacto.Scheme is "mailto" or "https"))
            throw new InvalidOperationException("Avisos:Contacto tiene que empezar por «mailto:» o «https://», o estar vacío.");
        if (avisos.Proveedor == ProveedorAvisos.Falso
            && (radar.Modo != ModoEjecucion.Local || !ConfiguracionAgentes.EsTemporal(radar.RutaBaseDatosEfectiva())
                || string.IsNullOrWhiteSpace(avisos.CarpetaClaves)
                || !ConfiguracionAgentes.EsTemporal(Path.Combine(avisos.CarpetaClavesEfectiva(), ClavesVapid.Archivo))))
            throw new InvalidOperationException("Avisos:Proveedor=Falso solo se admite en modo Local, con la base de datos y Avisos:CarpetaClaves temporales (bajo %TEMP%).");
    }

    /// <summary>El sitio del resumen diario en la demo: no arranca nada.</summary>
    public sealed class SinResumen : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
