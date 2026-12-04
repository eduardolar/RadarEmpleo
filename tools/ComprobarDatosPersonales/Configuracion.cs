using System.Text.Json;
using System.Text.RegularExpressions;

namespace RadarEmpleo.ComprobarDatosPersonales;

/// <summary>
/// Un patrón genérico de <c>patrones.json</c>. Si la expresión tiene el grupo <c>valor</c>, solo se tapa (y se compara
/// con <see cref="Ignorar"/>) ese trozo. <see cref="PermitidoEn"/>: archivos (globs) donde el patrón no se busca.
/// </summary>
public sealed record Patron(string Tipo, string Regex, string? Validacion = null, List<string>? Ignorar = null, List<string>? PermitidoEn = null);

/// <summary>Una excepción de <c>permitidos.json</c>: el texto exacto que se permite en esos archivos, y por qué.</summary>
public sealed record Permitido(string Archivo, string Texto, string? Motivo);

/// <summary>La configuración está mal: el comprobador no busca nada y sale con 2.</summary>
public sealed class ErrorConfiguracion(string mensaje) : Exception(mensaje);

/// <summary>Un patrón listo para buscar.</summary>
public sealed record PatronCompilado(Patron Patron, Regex Expresion, Regex[] PermitidoEn, HashSet<string> Ignorar);

/// <summary>Los patrones genéricos y las excepciones, leídos de <c>scripts/datos-personales</c>.</summary>
public sealed record Configuracion(IReadOnlyList<PatronCompilado> Patrones, IReadOnlyList<(Regex Archivo, Permitido Permitido)> Permitidos)
{
    public static readonly string[] Validaciones = ["dni", "correo"];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip };

    private sealed record ArchivoPatrones(List<Patron>? Patrones);

    private sealed record ArchivoPermitidos(List<Permitido>? Permitidos);

    /// <summary>Lee <c>patrones.json</c> y <c>permitidos.json</c>. Una excepción sin motivo es un error.</summary>
    public static Configuracion Cargar(string carpeta)
    {
        var patrones = Leer<ArchivoPatrones>(carpeta, "patrones.json").Patrones ?? [];
        var permitidos = Leer<ArchivoPermitidos>(carpeta, "permitidos.json").Permitidos ?? [];
        if (patrones.Count == 0) throw new ErrorConfiguracion("patrones.json no tiene ningún patrón.");

        var compilados = patrones.Select((p, i) =>
        {
            if (string.IsNullOrWhiteSpace(p.Tipo) || string.IsNullOrWhiteSpace(p.Regex))
                throw new ErrorConfiguracion($"patrones.json: al patrón {i + 1} le falta el tipo o la expresión.");
            if (p.Validacion is { } v && !Validaciones.Contains(v))
                throw new ErrorConfiguracion($"patrones.json: el patrón «{p.Tipo}» tiene una validación desconocida.");
            Regex expresion;
            try
            {
                expresion = new Regex(p.Regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
            }
            catch (ArgumentException)
            {
                throw new ErrorConfiguracion($"patrones.json: la expresión del patrón «{p.Tipo}» no es válida.");
            }
            if ((p.PermitidoEn ?? []).Any(GlobAmplio))
                throw new ErrorConfiguracion($"patrones.json: el patrón «{p.Tipo}» tiene un permitidoEn que no nombra una carpeta o un archivo.");
            return new PatronCompilado(p, expresion, [.. (p.PermitidoEn ?? []).Select(Glob)],
                new HashSet<string>(p.Ignorar ?? [], StringComparer.OrdinalIgnoreCase));
        }).ToList();

        // Nunca se cita el texto de la excepción en el error: puede ser justo el dato que se quiere tapar.
        var excepciones = permitidos.Select((p, i) =>
            string.IsNullOrWhiteSpace(p.Archivo) || string.IsNullOrEmpty(p.Texto)
                ? throw new ErrorConfiguracion($"permitidos.json: a la excepción {i + 1} le falta el archivo o el texto.")
                : string.IsNullOrWhiteSpace(p.Motivo)
                    ? throw new ErrorConfiguracion($"permitidos.json: la excepción {i + 1} («{p.Archivo}») no tiene motivo.")
                    : GlobAmplio(p.Archivo)
                        ? throw new ErrorConfiguracion($"permitidos.json: la excepción {i + 1} no nombra una carpeta o un archivo.")
                        : (Glob(p.Archivo), p)).ToList();
        return new Configuracion(compilados, excepciones);
    }

    /// <summary>
    /// Un glob que no nombra una carpeta o un archivo y lo taparía casi todo: quitando una extensión final («*.md»), no le
    /// queda ningún trozo literal (entre comodines y barras) de dos letras o cifras. Se rechazan «*», «**/*.*», «**/*.cs»,
    /// «**/*s» o «*a*/**»; valen «README.md», «docs/*.md», «*.Tests.cs» o «**/*.spec.ts».
    /// </summary>
    public static bool GlobAmplio(string glob) =>
        !Regex.Split(Regex.Replace(glob.Replace('\\', '/'), @"(^|/)\*\.[^/.*?]+$", "$1"), @"[*?/]")
            .Any(trozo => trozo.Count(char.IsLetterOrDigit) >= 2);

    /// <summary>Un glob de rutas con «/» (<c>*</c>, <c>**</c> y <c>?</c>) como expresión anclada.</summary>
    public static Regex Glob(string glob)
    {
        var texto = Regex.Escape(glob.Replace('\\', '/'))
            .Replace(@"\*\*/", "(?:.*/)?").Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
        return new Regex($"^{texto}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static T Leer<T>(string carpeta, string nombre)
    {
        var ruta = Path.Combine(carpeta, nombre);
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(ruta), Json)
                ?? throw new ErrorConfiguracion($"{nombre} está vacío.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ErrorConfiguracion($"No se puede leer {nombre} en la carpeta de configuración.");
        }
        catch (JsonException e)
        {
            throw new ErrorConfiguracion($"{nombre} no es un JSON válido (línea {e.LineNumber + 1}).");
        }
    }
}
