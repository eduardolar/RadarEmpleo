namespace RadarEmpleo.Api.Configuracion;

/// <summary>Cómo se ejecuta la app: en el PC de Eduardo (Local) o como demo pública con datos inventados (Demo).</summary>
public enum ModoEjecucion
{
    Local,
    Demo
}

/// <summary>Sección <c>RadarEmpleo</c> de appsettings.</summary>
public sealed class OpcionesRadar
{
    public const string Seccion = "RadarEmpleo";

    public ModoEjecucion Modo { get; set; } = ModoEjecucion.Local;

    /// <summary>
    /// Ruta del archivo SQLite. Admite variables de entorno (<c>%LOCALAPPDATA%</c>). Si está vacía se usa
    /// <c>%LOCALAPPDATA%\RadarEmpleo\radar.db</c> (en Linux, <c>~/.local/share/RadarEmpleo/radar.db</c>).
    /// </summary>
    public string? RutaBaseDatos { get; set; }

    /// <summary>
    /// Carpeta Curriculum. Admite variables de entorno. La app lee de ella el registro y solo escribe
    /// <c>radar\candidaturas.md</c> y, cuando Eduardo lo edita, <c>perfil-busqueda.md</c>. Si está vacía, la importación
    /// avisa y el radar no se genera.
    /// </summary>
    public string? CarpetaCurriculum { get; set; }

    /// <summary>
    /// Carpeta de las copias que se hacen de <c>perfil-busqueda.md</c> antes de guardarlo desde la app. Admite variables
    /// de entorno. Vacía: <c>copias\perfil</c> junto a la base de datos (<c>%LOCALAPPDATA%\RadarEmpleo\copias\perfil</c>
    /// con la BD por defecto; con una BD temporal, también temporal).
    /// </summary>
    public string? CarpetaCopiasPerfil { get; set; }

    /// <summary>
    /// Si Eduardo puede editar <c>perfil-busqueda.md</c> desde la app (solo desde el PC y en modo Local). Con false, el
    /// perfil solo se lee, como antes de la F14.
    /// </summary>
    public bool EditarPerfil { get; set; } = true;

    /// <summary>Carpeta final de las copias del perfil, con las variables de entorno expandidas.</summary>
    public string CarpetaCopiasPerfilEfectiva() =>
        string.IsNullOrWhiteSpace(CarpetaCopiasPerfil)
            ? Path.Combine(Path.GetDirectoryName(RutaBaseDatosEfectiva())!, "copias", "perfil")
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(CarpetaCopiasPerfil));

    /// <summary>
    /// Comprueba al arrancar que las copias del perfil no van dentro de la carpeta Curriculum: ahí las leerían los agentes
    /// (y la tarea de los lunes), y la app no escribe en Curriculum nada más que el radar y el perfil.
    /// </summary>
    /// <exception cref="InvalidOperationException">La carpeta de las copias es Curriculum o está dentro.</exception>
    public void ExigirCopiasPerfilFueraDeCurriculum()
    {
        if (EstaEnCurriculum(CarpetaCopiasPerfilEfectiva()))
            throw new InvalidOperationException("Las copias del perfil (RadarEmpleo:CarpetaCopiasPerfil, o la carpeta de la base de datos) no pueden ir dentro de la carpeta Curriculum.");
    }

    /// <summary>¿Es <paramref name="carpeta"/> (ruta completa) la carpeta Curriculum o está dentro? Sin Curriculum, no.</summary>
    public bool EstaEnCurriculum(string carpeta)
    {
        if (string.IsNullOrWhiteSpace(CarpetaCurriculum)) return false;
        var curriculum = ConBarraFinal(Path.GetFullPath(Environment.ExpandEnvironmentVariables(CarpetaCurriculum)));
        var comparacion = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return ConBarraFinal(carpeta).StartsWith(curriculum, comparacion);
    }

    private static string ConBarraFinal(string carpeta) => Path.TrimEndingDirectorySeparator(carpeta) + Path.DirectorySeparatorChar;

    /// <summary>
    /// Comprueba al arrancar que la ruta de la BD es solo una ruta: con «;», «=» o comillas podría llevar otra cadena de
    /// conexión dentro (<c>x.db;Data Source=…\radar.db</c>).
    /// </summary>
    /// <exception cref="InvalidOperationException">La ruta tiene alguno de esos caracteres.</exception>
    public void ExigirRutaBaseDatosValida()
    {
        foreach (var ruta in new[] { RutaBaseDatos ?? "", RutaBaseDatosEfectiva() })
            if (ruta.IndexOfAny([';', '=', '"', '\'']) >= 0)
                throw new InvalidOperationException("RadarEmpleo:RutaBaseDatos no puede llevar «;», «=» ni comillas: tiene que ser solo la ruta del archivo.");
    }

    /// <summary>Ruta final del archivo de la base de datos, con las variables de entorno expandidas.</summary>
    public string RutaBaseDatosEfectiva()
    {
        if (!string.IsNullOrWhiteSpace(RutaBaseDatos))
            return Path.GetFullPath(Environment.ExpandEnvironmentVariables(RutaBaseDatos));

        var datosLocales = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(datosLocales, "RadarEmpleo", "radar.db");
    }
}

/// <summary>Qué lanza las ejecuciones de los agentes.</summary>
public enum TipoEjecutor
{
    /// <summary>Claude Code de verdad (<c>claude.exe</c>).</summary>
    Cli,
    /// <summary>Respuestas inventadas, sin Claude ni gasto: solo en modo Local y con una BD que no sea la de por defecto.</summary>
    Falso
}

/// <summary>
/// Sección <c>Agentes</c> de appsettings (llegan en la F7). Apagados por defecto: solo se encienden en el PC, y sus
/// endpoints solo responden por el endpoint de Kestrel «Local».
/// </summary>
public sealed class OpcionesAgentes
{
    public const string Seccion = "Agentes";

    /// <summary>Versión de Claude Code con la que se comprobaron los argumentos (paso 0 de la F7).</summary>
    public const string VersionComprobada = "2.1.185";

    public bool Habilitado { get; set; }

    /// <summary>
    /// Ruta de <c>claude.exe</c>. Admite variables de entorno. Vacía: el que instala npm,
    /// <c>%APPDATA%\npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe</c> (sin pasar por <c>claude.cmd</c>).
    /// </summary>
    public string? RutaClaude { get; set; }

    /// <summary>Si la instalada es otra, Ajustes lo dice (pero no se bloquea).</summary>
    public string VersionProbada { get; set; } = VersionComprobada;

    /// <summary>Tope de gasto de un día de Madrid. Se cambiará desde Ajustes en la F11.</summary>
    public decimal TopeGastoDiarioUsd { get; set; } = 15m;

    /// <summary>Tope de uso de una preparación de CV y carta, sumando todos sus pasos (F8).</summary>
    public decimal TopePreparacionUsd { get; set; } = 4.50m;

    public TipoEjecutor Ejecutor { get; set; } = TipoEjecutor.Cli;

    /// <summary>Van antes de los argumentos de la tarea. Solo para los tests (<c>ClaudeSimulado.dll</c>).</summary>
    public List<string> ArgumentosPrevios { get; set; } = [];

    /// <summary>
    /// Carpeta de <c>logs\</c> y <c>ejecuciones\</c> (con datos personales; nunca se sirven). Vacía: la de la base de
    /// datos (<c>%LOCALAPPDATA%\RadarEmpleo</c> con la BD por defecto).
    /// </summary>
    public string? CarpetaDatos { get; set; }

    /// <summary>Respuestas del ejecutor falso. Vacía: <c>datos-ejemplo\agentes</c> junto a la API.</summary>
    public string? CarpetaRespuestasFalso { get; set; }

    /// <summary>
    /// El <c>--model</c> de ExtraerRegistro («sonnet», «claude-haiku-4-5»…). Vacío: el de su definición («haiku»). Se
    /// comprueba al arrancar (<see cref="ConfiguracionAgentes.ExigirModeloValido(OpcionesAgentes)"/>).
    /// </summary>
    public string? ModeloExtraerRegistro { get; set; }

    /// <summary>
    /// El <c>--model</c> de Rastreo («sonnet», «claude-haiku-4-5»…). Vacío: el de por defecto de Claude. Se comprueba al
    /// arrancar (<see cref="ConfiguracionAgentes.ExigirModeloValido(OpcionesAgentes)"/>).
    /// </summary>
    public string? ModeloRastreo { get; set; }

    /// <summary>
    /// El <c>--model</c> de Redactar («sonnet», «claude-haiku-4-5»…). Vacío: el de por defecto de Claude. Se comprueba al
    /// arrancar (<see cref="ConfiguracionAgentes.ExigirModeloValido(OpcionesAgentes)"/>).
    /// </summary>
    public string? ModeloRedactar { get; set; }

    /// <summary>
    /// El <c>--model</c> de Revisar. Vacío: el de por defecto de Claude. «sonnet» solo si una prueba real demuestra que caza
    /// los datos inventados igual (decisión de Eduardo del 30/11). Se comprueba al arrancar
    /// (<see cref="ConfiguracionAgentes.ExigirModeloValido(OpcionesAgentes)"/>).
    /// </summary>
    public string? ModeloRevisar { get; set; }

    /// <summary>
    /// El <c>--model</c> de MejorarPerfil («sonnet», «claude-haiku-4-5»…). Vacío: el de por defecto de Claude. Se comprueba
    /// al arrancar (<see cref="ConfiguracionAgentes.ExigirModeloValido(OpcionesAgentes)"/>).
    /// </summary>
    public string? ModeloMejorarPerfil { get; set; }

    /// <summary>
    /// El <c>--model</c> de «Responder las preguntas» del formulario de un portal (F10b). Vacío: el de su definición
    /// («sonnet»). Se comprueba al arrancar (<see cref="ConfiguracionAgentes.ExigirModeloValido(OpcionesAgentes)"/>).
    /// </summary>
    public string? ModeloResponderFormulario { get; set; }

    /// <summary>
    /// El <c>--model</c> de «Preparar la entrevista con Claude» (F15). Vacío: el de por defecto de Claude. Se comprueba al
    /// arrancar (<see cref="ConfiguracionAgentes.ExigirModeloValido(OpcionesAgentes)"/>).
    /// </summary>
    public string? ModeloPrepararEntrevista { get; set; }

    /// <summary>
    /// El <c>--model</c> de «Mejorar mi LinkedIn» (F16a). Vacío: el de por defecto de Claude. Se comprueba al arrancar
    /// (<see cref="ConfiguracionAgentes.ExigirModeloValido(OpcionesAgentes)"/>).
    /// </summary>
    public string? ModeloMejorarLinkedIn { get; set; }

    /// <summary>
    /// El <c>--model</c> del «Borrador de mensaje al reclutador» (F16b). Vacío: el de su definición («sonnet»). Se comprueba
    /// al arrancar (<see cref="ConfiguracionAgentes.ExigirModeloValido(OpcionesAgentes)"/>).
    /// </summary>
    public string? ModeloMensajeReclutador { get; set; }

    /// <summary>Ruta final de <c>claude.exe</c>, con las variables de entorno expandidas.</summary>
    public string RutaClaudeEfectiva() => RadarEmpleo.Services.Agentes.RutasClaude.Efectiva(RutaClaude);
}
