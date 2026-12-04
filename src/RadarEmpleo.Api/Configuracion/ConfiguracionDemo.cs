using Microsoft.Extensions.Options;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Demo;
using RadarEmpleo.Services.Ofertas;
using RadarEmpleo.Services.Pdf;

namespace RadarEmpleo.Api.Configuracion;

/// <summary>
/// Lo que cambia en la demo (<see cref="ModoEjecucion.Demo"/>), además de los filtros de cada petición: los servicios que
/// lanzan procesos o salen a internet se cambian por los apagados (<see cref="Apagados"/>), la cola de Claude no arranca y,
/// antes de abrir la BD, se comprueba que la demo no puede tocar la de Eduardo ni hacerse pasar por su PC.
/// </summary>
public static class ConfiguracionDemo
{
    public const string MensajeBaseDatos =
        "En la demo, RadarEmpleo:RutaBaseDatos tiene que ser una ruta propia: nunca la de por defecto (%LOCALAPPDATA%\\RadarEmpleo\\radar.db), porque la demo la borra y la vuelve a rellenar.";
    public const string MensajeEndpointLocal =
        "En la demo no puede haber endpoint «Local» (Kestrel:Endpoints:Local:Url): es el del PC. Déjalo vacío y usa «Publico».";
    public const string MensajeAgentes = "En la demo, Agentes:Habilitado tiene que ser false.";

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

    /// <summary>
    /// Al arrancar en la demo, antes de abrir la BD: una BD propia (nunca la de por defecto ni otra ruta a la misma, por
    /// <see cref="ConfiguracionAgentes.EsLaDeVerdad"/>), sin endpoint «Local» y con los agentes apagados. En Local no mira nada.
    /// </summary>
    /// <exception cref="InvalidOperationException">La demo no puede arrancar así.</exception>
    public static void ExigirArranqueSeguro(OpcionesRadar radar, OpcionesAgentes agentes, IConfiguration configuracion)
    {
        if (radar.Modo == ModoEjecucion.Local) return;
        if (string.IsNullOrWhiteSpace(radar.RutaBaseDatos)
            || ConfiguracionAgentes.CarpetasDatosPosibles().Any(carpeta => ConfiguracionAgentes.EsLaDeVerdad(radar.RutaBaseDatosEfectiva(), carpeta)))
            throw new InvalidOperationException(MensajeBaseDatos);
        if (!string.IsNullOrWhiteSpace(configuracion["Kestrel:Endpoints:Local:Url"]))
            throw new InvalidOperationException(MensajeEndpointLocal);
        if (agentes.Habilitado) throw new InvalidOperationException(MensajeAgentes);
    }

    /// <summary>
    /// La sección <c>Kestrel</c> con la que se configura el servidor. En la demo, sin los endpoints con <c>Url</c> vacía:
    /// <c>appsettings.json</c> trae «Local» y «Remoto», y la demo los apaga dejándolos vacíos (Kestrel no admite un endpoint
    /// sin <c>Url</c>). En Local, la sección tal cual.
    /// </summary>
    public static IConfiguration SeccionKestrel(IConfiguration configuracion)
    {
        var kestrel = configuracion.GetSection("Kestrel");
        if (configuracion.GetSection(OpcionesRadar.Seccion).GetValue<ModoEjecucion?>(nameof(OpcionesRadar.Modo)) is null or ModoEjecucion.Local)
            return kestrel;
        var vacios = kestrel.GetSection("Endpoints").GetChildren()
            .Where(endpoint => string.IsNullOrWhiteSpace(endpoint["Url"]))
            .Select(endpoint => $"Endpoints:{endpoint.Key}")
            .ToList();
        return new ConfigurationBuilder()
            .AddInMemoryCollection(kestrel.AsEnumerable(makePathsRelative: true)
                .Where(clave => !vacios.Any(vacio => clave.Key.Equals(vacio, StringComparison.OrdinalIgnoreCase)
                    || clave.Key.StartsWith(vacio + ":", StringComparison.OrdinalIgnoreCase))))
            .Build();
    }
}
