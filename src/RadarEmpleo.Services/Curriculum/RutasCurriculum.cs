namespace RadarEmpleo.Services.Curriculum;

/// <summary>
/// Rutas fijas dentro de la carpeta Curriculum de Eduardo: el registro (solo se lee), el perfil (se lee y, desde la
/// F14, se guarda con <see cref="IEscritorPerfil"/>), las carpetas de las que se pueden abrir documentos y el radar
/// (lo que la app genera ahí). Va aparte
/// de las opciones de la API porque Services no referencia a Api.
/// </summary>
public sealed class RutasCurriculum
{
    /// <summary>Nombre del registro de candidaturas dentro de la carpeta.</summary>
    public const string ArchivoRegistro = "ofertas-enviadas.md";

    /// <summary>Lo que se le dice a Eduardo cuando no está la carpeta: sin rutas ni nombres de opciones.</summary>
    public const string MensajeSinCarpeta =
        "No se encuentra la carpeta Curriculum. Comprueba que sigue en su sitio (normalmente, en el Escritorio) y vuelve a intentarlo.";

    /// <summary>Nombre del perfil de búsqueda dentro de la carpeta.</summary>
    public const string ArchivoPerfil = "perfil-busqueda.md";

    /// <summary>
    /// Lo que se le dice a Eduardo cuando la carpeta está pero falta el registro: qué es, cómo se llama y qué
    /// hacer. «Vuelve a intentarlo» y no «vuelve a lanzar…»: sale igual al importar que en una tarea de Claude.
    /// </summary>
    public const string MensajeSinRegistro =
        $"Falta tu registro de candidaturas ({ArchivoRegistro}) en la carpeta Curriculum. Ponlo ahí y vuelve a intentarlo.";

    /// <summary>Lo mismo cuando falta el perfil (sale en la pantalla del perfil y al analizar el encaje).</summary>
    public const string MensajeSinPerfil =
        $"Falta tu perfil de búsqueda ({ArchivoPerfil}) en la carpeta Curriculum. Ponlo ahí y vuelve a intentarlo.";

    /// <summary>El mensaje de que falta un archivo de la carpeta, por su nombre.</summary>
    public static string MensajeSinArchivo(string nombre) => nombre switch
    {
        ArchivoRegistro => MensajeSinRegistro,
        ArchivoPerfil => MensajeSinPerfil,
        _ => $"Falta {nombre} en la carpeta Curriculum. Ponlo ahí y vuelve a intentarlo.",
    };

    /// <summary>Carpeta de los CV y cartas de cada semana («Candidaturas\Semana …»).</summary>
    public const string CarpetaCandidaturas = "Candidaturas";

    /// <summary>Carpeta de los CV antiguos.</summary>
    public const string CarpetaArchivo = "Archivo";

    /// <summary>
    /// Únicas subcarpetas de las que se pueden abrir documentos. Además valen los archivos sueltos de la
    /// raíz (solo el primer nivel). Nunca «Documentos personales» (DNI, certificados) ni «Marca personal».
    /// </summary>
    public static readonly IReadOnlyList<string> CarpetasPermitidas = [CarpetaCandidaturas, CarpetaArchivo];

    private const string ArchivoRadarEnvios = "envios.md";

    private static readonly string[] RutaRelativaRadar = ["radar", "candidaturas.md"];

    /// <param name="carpeta">Carpeta configurada. Admite variables de entorno; vacía significa sin carpeta.</param>
    public RutasCurriculum(string? carpeta)
    {
        Carpeta = string.IsNullOrWhiteSpace(carpeta)
            ? null
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(carpeta));
    }

    /// <summary>Carpeta configurada, o null si no hay ninguna.</summary>
    public string? Carpeta { get; }

    /// <summary>¿Está configurada y existe de verdad en el disco?</summary>
    public bool HayCarpeta => Carpeta is not null && Directory.Exists(Carpeta);

    /// <summary>Ruta del registro, o null si no hay carpeta configurada.</summary>
    public string? Registro => Carpeta is null ? null : Path.Combine(Carpeta, ArchivoRegistro);

    /// <summary>Ruta de <c>radar\candidaturas.md</c>, o null si no hay carpeta configurada.</summary>
    public string? Radar => Carpeta is null ? null : Path.Combine([Carpeta, .. RutaRelativaRadar]);

    /// <summary>Ruta de <c>radar\envios.md</c> (los correos que han salido), o null si no hay carpeta configurada.</summary>
    public string? RadarEnvios => CarpetaRadar is null ? null : Path.Combine(CarpetaRadar, ArchivoRadarEnvios);

    /// <summary>Carpeta <c>radar\</c>, la única en la que escribe la app; null si no hay carpeta configurada.</summary>
    public string? CarpetaRadar => Carpeta is null ? null : Path.Combine(Carpeta, RutaRelativaRadar[0]);

    /// <summary>Ruta del perfil de búsqueda, o null si no hay carpeta configurada.</summary>
    public string? Perfil => Carpeta is null ? null : Path.Combine(Carpeta, ArchivoPerfil);

    /// <summary>Carpeta <c>rastreos\</c> de la tarea de los lunes, o null si no hay carpeta configurada.</summary>
    public string? CarpetaRastreos => Carpeta is null ? null : Path.Combine(Carpeta, CarpetaInformesRastreo);

    /// <summary>Carpeta de los informes de la tarea de los lunes («rastreos\rastreo_AAAA-MM-DD.md»).</summary>
    public const string CarpetaInformesRastreo = "rastreos";

    /// <summary>
    /// Crea una subcarpeta de la Curriculum (con las de en medio), pero solo si la Curriculum ya existe: la app nunca vuelve
    /// a crear la raíz. La demo cambia su Curriculum por otra con dos renombrados, y una raíz creada entre medias lo rompería.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">No hay carpeta configurada o no está en el disco.</exception>
    public void CrearSubcarpeta(string carpeta) => CrearSubcarpeta(Carpeta, carpeta);

    /// <summary>
    /// Crea <paramref name="carpeta"/> (con las de en medio) solo si <paramref name="raiz"/> está en el disco: lo mira con
    /// <see cref="Directory.Exists(string)"/> justo antes de crearla, así que la raíz nunca se vuelve a crear (salvo que
    /// desaparezca justo entre las dos llamadas).
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">No hay raíz o no está en el disco.</exception>
    public static void CrearSubcarpeta(string? raiz, string carpeta)
    {
        if (raiz is null || !Directory.Exists(raiz)) throw new DirectoryNotFoundException(MensajeSinCarpeta);
        Directory.CreateDirectory(carpeta);
    }
}
