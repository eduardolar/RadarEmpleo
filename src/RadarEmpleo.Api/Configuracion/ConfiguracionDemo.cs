using Microsoft.Extensions.Options;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Demo;
using RadarEmpleo.Services.Ofertas;
using RadarEmpleo.Services.Pdf;

namespace RadarEmpleo.Api.Configuracion;

/// <summary>
/// Lo que cambia en la demo (<see cref="ModoEjecucion.Demo"/>), además de los filtros de cada petición: los servicios que
/// lanzan procesos o salen a internet se cambian por los apagados (<see cref="Apagados"/>) y la cola de Claude no arranca.
/// </summary>
public static class ConfiguracionDemo
{
    /// <summary>
    /// ¿Va la app como demo? Se lee de las opciones al resolver (no al crear el builder), como la ruta de la BD, para que
    /// valga también la configuración de los tests. Cualquier modo que no sea Local cuenta como demo: falla cerrado.
    /// </summary>
    public static bool EsDemo(IServiceProvider servicios) =>
        servicios.GetRequiredService<IOptions<OpcionesRadar>>().Value.Modo != ModoEjecucion.Local;

    /// <summary>
    /// Cambia el registro de los servicios peligrosos (Claude, Word, la descarga de ofertas, MSAL y Graph) por uno que, en
    /// la demo, da el apagado sin llegar a crear el de verdad; en Local, el de siempre. Va después de registrarlos.
    /// </summary>
    public static void ApagarServiciosPeligrosos(IServiceCollection servicios)
    {
        Apagar<IEjecutorClaude>(servicios, () => new EjecutorClaudeApagado());
        Apagar<IConversorPdf>(servicios, () => new ConversorPdfApagado());
        Apagar<IDescargadorOfertas>(servicios, () => new DescargadorOfertasApagado());
        Apagar<IIdentidadCorreo>(servicios, () => new IdentidadCorreoApagada());
        Apagar<IEnviadorCorreo>(servicios, () => new EnviadorCorreoApagado());
    }

    private static void Apagar<T>(IServiceCollection servicios, Func<T> apagado) where T : class
    {
        var original = servicios.Single(d => d.ServiceType == typeof(T));
        if (original.Lifetime != ServiceLifetime.Singleton || original.ImplementationFactory is not { } fabrica)
            throw new InvalidOperationException($"{typeof(T).Name} tiene que registrarse como singleton con fábrica para poder apagarlo en la demo.");
        servicios.Remove(original);
        servicios.AddSingleton(sp => EsDemo(sp) ? apagado() : (T)fabrica(sp));
    }

    /// <summary>La cola de Claude (<see cref="ProcesadorEjecuciones"/>), solo en Local: en la demo no se construye.</summary>
    public static IHostedService ColaDeAgentes(IServiceProvider servicios) =>
        EsDemo(servicios) ? new SinCola() : ActivatorUtilities.CreateInstance<ProcesadorEjecuciones>(servicios);

    /// <summary>El sitio de la cola en la demo: no arranca nada.</summary>
    public sealed class SinCola : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
