using System.IO.Enumeration;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Rastreos;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Foto de la carpeta Curriculum antes de lanzar una tarea que puede escribir en ella, para saber después si ha cambiado
/// algo que no le tocaba (no solo el registro y el perfil, que ya tienen sus hashes: también los CV y cartas de
/// <c>Candidaturas\</c>, los demás informes de <c>rastreos\</c> y todo lo demás). De cada archivo guarda la ruta relativa,
/// el tamaño y la fecha de modificación, sin leerlo: así una Curriculum grande no cuesta más que listarla. Solo se calcula
/// el hash de lo dudoso: los archivos modificados en los últimos segundos (o con fecha futura), en los que una reescritura
/// podría dejar la misma fecha (sistemas de archivos con fechas de 2 s); esos se comparan por contenido.
/// <para>
/// No cuentan: lo que la tarea puede escribir (<see cref="Permitidas"/>: el informe de su Rastreo); lo que la propia app ha
/// escrito desde la foto (<see cref="EscriturasDeLaApp"/>: publicar una preparación, «Ya lo he corregido», los <c>.md</c>
/// de <c>radar\</c>), pero solo si el archivo tiene justo el contenido que apuntó; los temporales con los que la app
/// escribe una de esas rutas (<c>&lt;ruta&gt;.&lt;guid&gt;.tmp</c>), si la app ha apuntado esa ruta desde la foto; el
/// bloqueo compartido, que es de la propia ejecución; y los
/// archivos de bloqueo de Word (<c>~$…</c>), que aparecen al abrir un documento. Lo demás, lo cambie quien lo cambie,
/// cuenta: la app no puede saber si fue Claude o la persona.
/// </para>
/// <para>
/// Solo la necesitan las tareas que trabajan en Curriculum o tienen alguna herramienta que escribe
/// (<see cref="Vigila"/>): hoy, solo el Rastreo. Las demás van sin ninguna herramienta en su carpeta vacía de ejecución, así
/// que no pueden escribir nada en ningún sitio.
/// </para>
/// </summary>
public sealed class FotoCurriculum
{
    /// <summary>Cuántas rutas se nombran en el mensaje como mucho; las demás se cuentan.</summary>
    public const int RutasEnMensaje = 5;

    /// <summary>Lo reciente que tiene que ser un archivo para que se compare por contenido (ver la clase).</summary>
    public static readonly TimeSpan MargenDudoso = TimeSpan.FromSeconds(3);

    /// <summary>La de <see cref="RutasCurriculum.CarpetaRadar"/>, relativa a Curriculum.</summary>
    private const string CarpetaRadar = "radar";

    private static readonly string[] HerramientasQueEscriben = ["Write", "Edit", "MultiEdit", "NotebookEdit", "Bash"];

    private readonly string _raiz;
    private readonly HashSet<string> _permitidas;
    private readonly Dictionary<string, Archivo> _archivos;
    private readonly EscriturasDeLaApp? _escrituras;
    private readonly long _marca;

    private FotoCurriculum(string raiz, IEnumerable<string> permitidas, Dictionary<string, Archivo> archivos, EscriturasDeLaApp? escrituras,
        long marca)
    {
        _raiz = raiz;
        _escrituras = escrituras;
        _marca = marca;
        _permitidas = new HashSet<string>(permitidas, RutaSegura.Comparador);
        _archivos = archivos;
    }

    /// <summary>¿Hace falta foto con esta tarea? Si trabaja en Curriculum o tiene alguna herramienta que escribe.</summary>
    public static bool Vigila(DefinicionTarea definicion) =>
        definicion.Carpeta == CarpetaTrabajo.Curriculum
        || definicion.Herramientas.Split(',', StringSplitOptions.TrimEntries).Intersect(HerramientasQueEscriben).Any();

    /// <summary>
    /// Lo que la tarea puede escribir, con «/» y relativo a Curriculum: el informe del Rastreo que la app apuntó en sus
    /// parámetros (<see cref="NombreInformeRastreo.DeParametros"/>). Ninguno para las demás.
    /// </summary>
    public static IReadOnlyList<string> Permitidas(TareaAgente tarea, string? parametrosJson) =>
        tarea == TareaAgente.Rastreo && NombreInformeRastreo.DeParametros(parametrosJson) is { } nombre
            ? [$"{RutasCurriculum.CarpetaInformesRastreo}/{nombre}"]
            : [];

    /// <summary>
    /// Toma la foto de <paramref name="raiz"/>. Lo que la app apunte en <paramref name="escrituras"/> desde ahora no cuenta si
    /// casa su contenido. <paramref name="ahoraDisco"/> es la hora con la que se comparan las fechas de los archivos (por
    /// defecto la del sistema, que es la que ponen los archivos, no la del reloj de la app).
    /// </summary>
    /// <exception cref="IOException">No se puede listar la carpeta (por ejemplo, ha desaparecido).</exception>
    public static FotoCurriculum Tomar(string raiz, IEnumerable<string> permitidas, EscriturasDeLaApp? escrituras = null,
        DateTime? ahoraDisco = null)
    {
        // Antes de listar: lo que la app apunte mientras se lista también vale.
        var marca = escrituras?.Marca ?? 0;
        var dudosoDesde = (ahoraDisco ?? DateTime.UtcNow) - MargenDudoso;
        var archivos = Listar(raiz);
        foreach (var (ruta, archivo) in archivos.ToList())
            if (archivo.Fecha >= dudosoDesde) archivos[ruta] = archivo with { Hash = Hash(Path.Combine(raiz, ruta)) ?? "" };
        return new FotoCurriculum(raiz, permitidas, archivos, escrituras, marca);
    }

    /// <summary>
    /// Vuelve a listar la carpeta y devuelve, ordenadas, las rutas relativas (con «/») que han aparecido, cambiado o
    /// desaparecido desde la foto, sin las que no cuentan. Vacía si no ha cambiado nada. Un borrado siempre cuenta: la app
    /// nunca borra nada en Curriculum.
    /// </summary>
    /// <exception cref="IOException">No se puede listar la carpeta.</exception>
    /// <exception cref="UnauthorizedAccessException">No se puede entrar en la carpeta.</exception>
    public IReadOnlyList<string> Cambios()
    {
        var despues = Listar(_raiz);
        var cambiados = despues.Where(d => !_archivos.TryGetValue(d.Key, out var antes) || Distinto(d.Key, antes, d.Value))
            .Select(d => d.Key)
            .Where(r => !NoCuenta(r, _marca) && !DeLaApp(r));
        // Que desaparezca un temporal de la app no mete nada: vale con que la app haya escrito alguna vez esa ruta.
        var borrados = _archivos.Keys.Where(r => !despues.ContainsKey(r) && !NoCuenta(r, 0));
        return cambiados.Concat(borrados).Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// El error de la ejecución: nombra las rutas relativas (como mucho <see cref="RutasEnMensaje"/>), nunca la carpeta
    /// entera. Puro.
    /// </summary>
    public static string Mensaje(IReadOnlyList<string> cambios)
    {
        var nombradas = string.Join(", ", cambios.Take(RutasEnMensaje).Select(r => $"«{r}»"));
        var resto = cambios.Count - RutasEnMensaje;
        var mas = resto switch
        {
            <= 0 => "",
            1 => " y 1 archivo más",
            _ => $" y {resto} archivos más"
        };
        // Sin «reinténtala»: volver a lanzarla gasta otra vez. «Aplicar igualmente» irá aparte.
        return $"Mientras buscaba ha cambiado en tu carpeta Curriculum: {nombradas}{mas}. " +
               "Si lo has cambiado tú, no pasa nada; el informe no se ha aplicado por si acaso.";
    }

    private bool Distinto(string ruta, Archivo antes, Archivo ahora) =>
        antes.Tamano != ahora.Tamano || antes.Fecha != ahora.Fecha
        || antes.Hash is { } hash && Hash(Path.Combine(_raiz, ruta)) != hash;

    /// <summary>
    /// Lo ha escrito la app desde la foto y tiene justo el contenido de alguno de sus apuntes desde entonces (no solo el
    /// último: ver <see cref="EscriturasDeLaApp.ContieneDesde"/>).
    /// </summary>
    private bool DeLaApp(string ruta) =>
        _escrituras is not null && _escrituras.HayDesde(ruta, _marca) && Hash(Path.Combine(_raiz, ruta)) is { } hash
        && _escrituras.ContieneDesde(ruta, hash, _marca);

    /// <param name="desde">Desde qué marca tiene que haber apuntado la app la ruta de un temporal para que no cuente.</param>
    private bool NoCuenta(string ruta, long desde)
    {
        if (_permitidas.Contains(ruta)) return true;
        var nombre = ruta[(ruta.LastIndexOf('/') + 1)..];
        if (nombre.StartsWith("~$", StringComparison.Ordinal)) return true;
        // El temporal con el que la app escribe una ruta suya («Ya lo he corregido», el exportador de radar\):
        // «<ruta>.<guid>.tmp», solo si la app ha apuntado esa ruta desde la foto (los escritores apuntan antes de escribirlo).
        if (RutaDelTemporal(ruta) is { } escrita && _escrituras?.HayDesde(escrita, desde) == true) return true;
        // Solo el primer nivel de radar\, que es donde está el bloqueo compartido (los .md exportados solo no cuentan si
        // casan con lo que apuntó la app, DeLaApp).
        return RutaSegura.Comparador.Equals(ruta, $"{CarpetaRadar}/{nombre}") && nombre == BloqueoCompartido.NombreArchivo;
    }

    /// <summary>
    /// De «&lt;ruta&gt;.&lt;32 hexadecimales&gt;.tmp» (los temporales de la app, con un Guid «N»), la ruta que se está
    /// escribiendo; null si no tiene esa forma.
    /// </summary>
    private static string? RutaDelTemporal(string ruta)
    {
        const int Cola = 1 + 32 + 4; // «.», el Guid y «.tmp».
        return ruta.Length > Cola && ruta.EndsWith(".tmp", StringComparison.Ordinal) && ruta[^Cola] == '.'
               && ruta[^(Cola - 1)..^4].All(char.IsAsciiHexDigitLower)
            ? ruta[..^Cola]
            : null;
    }

    private static Dictionary<string, Archivo> Listar(string raiz)
    {
        var opciones = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            // También los ocultos y los de sistema (los de «.» en Linux).
            AttributesToSkip = 0
        };
        var archivos = new FileSystemEnumerable<(string Ruta, Archivo Archivo)>(raiz,
            (ref FileSystemEntry e) => (e.ToFullPath(), new Archivo(e.Length, e.LastWriteTimeUtc.UtcDateTime)), opciones)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory,
            // No se entra en enlaces ni junctions (podrían llevar fuera o a un bucle); sí en las carpetas de OneDrive, que
            // también son puntos de reanálisis pero no enlaces.
            ShouldRecursePredicate = (ref FileSystemEntry e) =>
                (e.Attributes & FileAttributes.ReparsePoint) == 0 || NoEsEnlace(e.ToFullPath())
        };
        var foto = new Dictionary<string, Archivo>(RutaSegura.Comparador);
        foreach (var (ruta, archivo) in archivos) foto[RutaSegura.Relativa(raiz, ruta)] = archivo;
        return foto;
    }

    /// <summary>¿La carpeta no es un enlace ni una junction? Si no se puede saber (sin acceso), no se entra.</summary>
    private static bool NoEsEnlace(string carpeta)
    {
        try
        {
            return new DirectoryInfo(carpeta).LinkTarget is null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>SHA-256 del archivo, o null si no se puede leer ahora (entonces cuenta como cambiado).</summary>
    private static string? Hash(string ruta)
    {
        try
        {
            return EscriturasDeLaApp.HashDe(ruta);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <param name="Hash">Solo en los dudosos; "" si no se pudo leer.</param>
    private sealed record Archivo(long Tamano, DateTime Fecha, string? Hash = null);
}
