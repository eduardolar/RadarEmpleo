using Microsoft.Extensions.Options;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Curriculum;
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
    public const string MensajeBaseDatosEnRaiz =
        "En la demo, RadarEmpleo:RutaBaseDatos no puede estar en la raíz de una unidad: ponla en una carpeta propia de la demo.";
    public const string MensajeCurriculum =
        "En la demo, RadarEmpleo:CarpetaCurriculum tiene que ser una carpeta propia de la demo, dentro de la carpeta de su base de datos y fuera del perfil del usuario: nunca Desktop\\Curriculum ni otra carpeta del perfil.";
    public const string MensajePublicoSinUrl =
        "En la demo hace falta Kestrel:Endpoints:Publico:Url: es el único sitio por el que escucha.";

    /// <summary>Lo que hace escuchar al servidor fuera de los endpoints de Kestrel, y que la demo no admite.</summary>
    public static readonly string[] EscuchasDelHost = ["urls", "http_ports", "https_ports"];

    /// <summary>Por qué no arranca la demo con <paramref name="clave"/> en la configuración del host.</summary>
    public static string MensajeEscuchaDelHost(string clave) =>
        $"En la demo no se admite «{clave}» (ni --{clave} ni ASPNETCORE_{clave.ToUpperInvariant()}): se escucha solo por Kestrel:Endpoints:Publico:Url.";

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

    public const string MensajeModo = "RadarEmpleo:Modo tiene que ser «Local» o «Demo».";
    public const string MensajeCola = "En la demo no puede haber cola de Claude: hay un ProcesadorEjecuciones registrado.";

    /// <summary>El mensaje si en la demo <typeparamref name="T"/> no se resuelve apagado.</summary>
    public static string MensajeNoApagado<T>() =>
        $"En la demo, {typeof(T).Name} tiene que resolverse apagado: algo lo ha registrado después de apagarlo.";

    /// <summary>Al arrancar, con toda la configuración: un modo que no es Local ni Demo no arranca (no se adivina cuál era).</summary>
    /// <exception cref="InvalidOperationException">El modo no es ninguno de los dos.</exception>
    public static void ExigirModoValido(IConfiguration configuracion)
    {
        var modo = configuracion[$"{OpcionesRadar.Seccion}:{nameof(OpcionesRadar.Modo)}"];
        // Por el nombre: Enum.TryParse también admitiría «1» o «Local,Demo».
        if (modo is not null && !Enum.GetNames<ModoEjecucion>().Any(nombre => nombre.Equals(modo.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(MensajeModo);
    }

    /// <summary>
    /// Después de crear la app, en la demo: cada servicio peligroso, en todos sus registros, es el apagado, y no hay
    /// <see cref="ProcesadorEjecuciones"/>. Así un registro que llegue después de <see cref="ApagarServiciosPeligrosos"/> no se
    /// cuela. En Local no mira nada.
    /// </summary>
    /// <exception cref="InvalidOperationException">Algo peligroso no está apagado.</exception>
    public static void ExigirServiciosApagados(IServiceProvider servicios)
    {
        if (!EsDemo(servicios)) return;
        ExigirApagado<IEjecutorClaude, EjecutorClaudeApagado>(servicios);
        ExigirApagado<IConversorPdf, ConversorPdfApagado>(servicios);
        ExigirApagado<IDescargadorOfertas, DescargadorOfertasApagado>(servicios);
        ExigirApagado<IIdentidadCorreo, IdentidadCorreoApagada>(servicios);
        ExigirApagado<IEnviadorCorreo, EnviadorCorreoApagado>(servicios);
        if (servicios.GetServices<IHostedService>().Any(servicio => servicio is ProcesadorEjecuciones))
            throw new InvalidOperationException(MensajeCola);
    }

    private static void ExigirApagado<T, TApagado>(IServiceProvider servicios) where T : class
    {
        var todos = servicios.GetServices<T>().ToList();
        if (todos.Count == 0 || !todos.All(servicio => servicio is TApagado) || servicios.GetRequiredService<T>() is not TApagado)
            throw new InvalidOperationException(MensajeNoApagado<T>());
    }

    /// <summary>La persona de los nombres de archivo de la demo: inventada, nunca la de la configuración.</summary>
    public const string PersonaDemo = "Ejemplo_Persona";

    /// <summary><c>Preparacion:NombreArchivos</c>; en la demo, siempre <see cref="PersonaDemo"/>.</summary>
    public static OpcionesPreparacion Preparacion(IServiceProvider servicios) =>
        new(EsDemo(servicios) ? PersonaDemo : servicios.GetRequiredService<IConfiguration>()["Preparacion:NombreArchivos"]);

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
    /// Lo que necesita el sembrador de la demo. Solo es demo con <see cref="ModoEjecucion.Demo"/> (aquí no se falla cerrado
    /// como en <see cref="EsDemo"/>: lo seguro es no sembrar), con la Curriculum (que se vuelve a validar en cada resembrado),
    /// los datos de ejemplo que acompañan a la API y la ruta de la BD.
    /// </summary>
    public static OpcionesDemo OpcionesSiembra(IServiceProvider servicios)
    {
        var radar = servicios.GetRequiredService<IOptions<OpcionesRadar>>().Value;
        return new OpcionesDemo(radar.Modo == ModoEjecucion.Demo, radar.CarpetaCurriculum, OpcionesDemo.DatosEjemploJuntoAlEjecutable,
            radar.RutaBaseDatosEfectiva());
    }

    /// <summary>El resembrado de cada hora (<see cref="ResembradoDemo"/>), solo en la demo: en Local no se construye.</summary>
    public static IHostedService Resembrado(IServiceProvider servicios) =>
        EsDemo(servicios) ? ActivatorUtilities.CreateInstance<ResembradoDemo>(servicios) : new SinResembrado();

    /// <summary>El sitio del resembrado en Local: no arranca nada.</summary>
    public sealed class SinResembrado : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>
    /// Los topes de filas (<see cref="LimitesDemo"/>), solo en la demo, con los de <c>Demo:Topes</c> (o los de por
    /// defecto); en Local, ninguno.
    /// </summary>
    public static LimitesDemo Limites(IServiceProvider servicios) =>
        EsDemo(servicios)
            ? new LimitesDemo(servicios.GetRequiredService<IConfiguration>().GetSection("Demo:Topes").Get<TopesDemo>() ?? new TopesDemo())
            : LimitesDemo.Ninguno;

    /// <summary>
    /// <see cref="CandidaturasService"/> con el radar (<c>radar\candidaturas.md</c> y <c>radar\envios.md</c>) solo en Local.
    /// En la demo, los cambios de un visitante no lo vuelven a escribir entero (<see cref="SinRadar"/>): allí nadie lo lee, y
    /// el que deja el sembrador al sembrar se queda como está.
    /// </summary>
    public static CandidaturasService Candidaturas(IServiceProvider servicios) =>
        ActivatorUtilities.CreateInstance<CandidaturasService>(servicios,
            EsDemo(servicios) ? new SinRadar() : servicios.GetRequiredService<IExportadorRadar>());

    /// <summary>El radar de las escrituras de la demo: no escribe ni borra nada, y para quien pregunta está al día.</summary>
    public sealed class SinRadar : IExportadorRadar
    {
        public Task<bool> ExportarAsync() => Task.FromResult(true);
        public int LimpiarTemporalesHuerfanos() => 0;
    }

    /// <summary>
    /// Al arrancar en la demo, antes de abrir la BD: el entorno Production (en Development se enseñan los errores y la
    /// documentación), una BD propia (nunca la de por defecto ni otra ruta a la misma, por
    /// <see cref="ConfiguracionAgentes.EsLaDeVerdad"/>), una Curriculum propia (<see cref="RutasProtegidas.EsCurriculumDeLaDemo"/>), sin
    /// más endpoint que «Publico» (ni el del PC ni el del móvil), sin <c>urls</c>, <c>http_ports</c>, <c>https_ports</c> ni
    /// <c>preferHostingUrls</c>, con <c>AllowedHosts</c> concreto y con los agentes apagados. Lo que escucha de verdad se comprueba otra vez con el servidor
    /// en marcha (<see cref="ComprobacionEscuchaDemo"/>). En Local solo mira que <c>AllowedHosts</c> sea concreto (si no lo
    /// dice nadie, vale <see cref="ConfiguracionLocal.HostsPorDefecto"/>): nunca «*» ni vacío; y que todos los endpoints de
    /// Kestrel con <c>Url</c> sean de loopback (<see cref="ComprobacionEscuchaDemo.DeLoopback"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">La API no puede arrancar así.</exception>
    public static void ExigirArranqueSeguro(OpcionesRadar radar, OpcionesAgentes agentes, IConfiguration configuracion, string entorno)
    {
        if (radar.Modo == ModoEjecucion.Local)
        {
            if (!HostsConcretos(configuracion["AllowedHosts"])) throw new InvalidOperationException(MensajeHostsPermitidosLocal);
            // Lo de la configuración, antes de abrir la BD; lo que escucha de verdad, otra vez con el servidor en marcha.
            if (configuracion.GetSection("Kestrel:Endpoints").GetChildren()
                .Any(e => !string.IsNullOrWhiteSpace(e["Url"]) && !ComprobacionEscuchaDemo.DeLoopback(e["Url"])))
                throw new InvalidOperationException(ComprobacionEscuchaDemo.MensajeLocal);
            return;
        }
        if (!string.Equals(entorno, Environments.Production, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(MensajeEntorno);
        if (string.IsNullOrWhiteSpace(radar.RutaBaseDatos)
            || ConfiguracionAgentes.CarpetasDatosPosibles().Any(carpeta => ConfiguracionAgentes.EsLaDeVerdad(radar.RutaBaseDatosEfectiva(), carpeta)))
            throw new InvalidOperationException(MensajeBaseDatos);
        var carpetaBd = ConfiguracionAgentes.RutaReal(Path.GetDirectoryName(radar.RutaBaseDatosEfectiva())!);
        if (Path.TrimEndingDirectorySeparator(carpetaBd).Length <= Path.TrimEndingDirectorySeparator(Path.GetPathRoot(carpetaBd) ?? "").Length)
            throw new InvalidOperationException(MensajeBaseDatosEnRaiz);
        if (!CurriculumDeLaDemo(radar)) throw new InvalidOperationException(MensajeCurriculum);
        if (configuracion.GetSection("Kestrel:Endpoints").GetChildren()
                .FirstOrDefault(e => !string.IsNullOrWhiteSpace(e["Url"]) && !e.Key.Equals(EndpointPublico, StringComparison.OrdinalIgnoreCase)) is { } otro)
            throw new InvalidOperationException(MensajeEndpoint(otro.Key));
        if (string.IsNullOrWhiteSpace(configuracion[$"Kestrel:Endpoints:{EndpointPublico}:Url"]))
            throw new InvalidOperationException(MensajePublicoSinUrl);
        if (EscuchasDelHost.FirstOrDefault(clave => !string.IsNullOrWhiteSpace(configuracion[clave])) is { } escucha)
            throw new InvalidOperationException(MensajeEscuchaDelHost(escucha));
        // Todo lo que no sea vacío o «false» se rechaza: «1» o «yes» también podrían leerse como verdadero.
        if (configuracion["preferHostingUrls"] is { } preferir && !string.IsNullOrWhiteSpace(preferir)
            && !preferir.Trim().Equals(bool.FalseString, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(MensajeEscuchaDelHost("preferHostingUrls"));
        if (!HostsConcretos(configuracion["AllowedHosts"])) throw new InvalidOperationException(MensajeHostsPermitidos);
        if (agentes.Habilitado) throw new InvalidOperationException(MensajeAgentes);
    }

    public const string MensajeHostsPermitidos =
        "En la demo, AllowedHosts tiene que decir los nombres concretos por los que se entra (separados por «;»), nunca «*» ni vacío.";

    public const string MensajeHostsPermitidosLocal =
        "AllowedHosts tiene que decir los nombres concretos por los que se entra a la API (separados por «;», como «localhost;127.0.0.1;[::1]»), nunca «*» ni vacío. "
        + "La dirección del móvil (Movil:DireccionRemota) se añade sola.";

    /// <summary>¿Dice <c>AllowedHosts</c> solo nombres concretos? Ni vacío, ni «*», ni comodines como «*.onrender.com».</summary>
    public static bool HostsConcretos(string? hosts)
    {
        var nombres = (hosts ?? "").Split(';', StringSplitOptions.TrimEntries);
        return !string.IsNullOrWhiteSpace(hosts) && nombres.All(nombre => nombre.Length > 0 && !nombre.Contains('*'));
    }

    /// <summary>¿Es la carpeta Curriculum una de la demo? La misma comprobación que repite el preparador en cada resembrado.</summary>
    private static bool CurriculumDeLaDemo(OpcionesRadar radar) =>
        RutasProtegidas.EsCurriculumDeLaDemo(radar.CarpetaCurriculum, radar.RutaBaseDatosEfectiva());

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
