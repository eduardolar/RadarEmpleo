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
    public const string MensajeCurriculum =
        "En la demo, RadarEmpleo:CarpetaCurriculum tiene que ser una carpeta propia de la demo, dentro de la carpeta de su base de datos o de %TEMP%: nunca Desktop\\Curriculum ni otra carpeta del perfil del usuario.";
    /// <summary>El único endpoint de Kestrel que puede escuchar en la demo.</summary>
    public const string EndpointPublico = "Publico";

    /// <summary>Por qué no arranca la demo con el endpoint <paramref name="nombre"/> encendido.</summary>
    public static string MensajeEndpoint(string nombre) =>
        $"En la demo solo puede escuchar el endpoint «{EndpointPublico}»: deja vacía Kestrel:Endpoints:{nombre}:Url («Local» es el PC y «Remoto», el móvil).";
    public const string MensajeEntorno =
        "La demo solo se arranca en el entorno Production (ASPNETCORE_ENVIRONMENT=Production), nunca en Development.";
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
    /// Al arrancar en la demo, antes de abrir la BD: el entorno Production (en Development se enseñan los errores y la
    /// documentación), una BD propia (nunca la de por defecto ni otra ruta a la misma, por
    /// <see cref="ConfiguracionAgentes.EsLaDeVerdad"/>), una Curriculum propia (<see cref="CurriculumDeLaDemo"/>), sin
    /// más endpoint que «Publico» (ni el del PC ni el del móvil) y con los agentes apagados. En Local no mira nada.
    /// </summary>
    /// <exception cref="InvalidOperationException">La demo no puede arrancar así.</exception>
    public static void ExigirArranqueSeguro(OpcionesRadar radar, OpcionesAgentes agentes, IConfiguration configuracion, string entorno)
    {
        if (radar.Modo == ModoEjecucion.Local) return;
        if (entorno != Environments.Production) throw new InvalidOperationException(MensajeEntorno);
        if (string.IsNullOrWhiteSpace(radar.RutaBaseDatos)
            || ConfiguracionAgentes.CarpetasDatosPosibles().Any(carpeta => ConfiguracionAgentes.EsLaDeVerdad(radar.RutaBaseDatosEfectiva(), carpeta)))
            throw new InvalidOperationException(MensajeBaseDatos);
        if (!CurriculumDeLaDemo(radar)) throw new InvalidOperationException(MensajeCurriculum);
        if (configuracion.GetSection("Kestrel:Endpoints").GetChildren()
                .FirstOrDefault(e => !string.IsNullOrWhiteSpace(e["Url"]) && !e.Key.Equals(EndpointPublico, StringComparison.OrdinalIgnoreCase)) is { } otro)
            throw new InvalidOperationException(MensajeEndpoint(otro.Key));
        if (agentes.Habilitado) throw new InvalidOperationException(MensajeAgentes);
    }

    /// <summary>
    /// ¿Es la carpeta Curriculum una de la demo? No vacía; nunca dentro de una <c>Desktop\Curriculum</c> ni de la carpeta
    /// de datos de Eduardo; y dentro de %TEMP% (sin enlaces por el camino) o de la carpeta de la BD de la demo, siempre que
    /// no esté en el perfil del usuario. Se compara como <see cref="ConfiguracionAgentes.EsLaDeVerdad"/>: con los enlaces
    /// resueltos y por identidad de archivo de ella y sus padres.
    /// </summary>
    private static bool CurriculumDeLaDemo(OpcionesRadar radar)
    {
        if (string.IsNullOrWhiteSpace(radar.CarpetaCurriculum)) return false;
        var curriculum = Path.GetFullPath(Environment.ExpandEnvironmentVariables(radar.CarpetaCurriculum.Trim()));
        var perfiles = ConfiguracionAgentes.PerfilesUsuario();
        var prohibidas = perfiles.Select(perfil => Path.Combine(perfil, "Desktop"))
            .Append(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolderOption.DoNotVerify))
            .Where(escritorio => escritorio.Length > 0)
            .Select(escritorio => Path.Combine(escritorio, "Curriculum"))
            .Concat(ConfiguracionAgentes.CarpetasDatosPosibles());
        if (prohibidas.Any(prohibida => ConfiguracionAgentes.EstaDentro(curriculum, prohibida))) return false;
        if (ConfiguracionAgentes.EstaBajoTemporal(curriculum, Path.GetTempPath())) return true;

        var carpetaBd = Path.GetDirectoryName(radar.RutaBaseDatosEfectiva())!;
        return ConfiguracionAgentes.EstaDentro(curriculum, carpetaBd) && !ConfiguracionAgentes.EstaDentro(carpetaBd, curriculum)
            && !perfiles.Any(perfil => ConfiguracionAgentes.EstaDentro(curriculum, perfil));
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
