using System.Text.RegularExpressions;

namespace RadarEmpleo.ComprobarDatosPersonales;

/// <summary>
/// La consola: lee las opciones, elige los archivos según el modo y escribe los hallazgos tapados. Nunca escribe en el
/// repositorio ni en la carpeta que revisa.
/// </summary>
public static partial class Consola
{
    public const string VariablePrivados = "DATOS_PERSONALES_PRIVADOS";

    public const string Uso = """
        Comprobador de datos personales.
          arbol                 los archivos de git ls-files (sale con 1 si encuentra algo)
          carpeta <ruta>        todos los archivos de una carpeta, también los binarios y la .db (sale con 1 si encuentra algo)
          historial             lo añadido en git log -p --all y los mensajes: solo informa (sale con 0)
        Opcionales:
          --repo <ruta>         el repositorio (por defecto, la carpeta actual)
          --config <carpeta>    patrones.json y permitidos.json (por defecto, <repo>/scripts/datos-personales)
          --privados <archivo>  la lista privada, una entrada por línea (también en la variable DATOS_PERSONALES_PRIVADOS)
        Sale con 2 si la configuración o las opciones están mal, o si algún archivo no se ha podido revisar.
        """;

    // «@@ -1,2 +3,4 @@»: la línea nueva donde empieza el trozo.
    [GeneratedRegex(@"^@@ -[0-9,]+ \+(?<linea>[0-9]+)")]
    private static partial Regex CabeceraTrozo();

    public static int Ejecutar(IReadOnlyList<string> args, TextWriter salida, string? privadosEntorno)
    {
        string? modo = null, carpeta = null, repo = null, config = null, archivoPrivados = null;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] is "arbol" or "historial" && modo is null) modo = args[i];
            else if (args[i] is "carpeta" && modo is null && i + 1 < args.Count) (modo, carpeta) = ("carpeta", args[++i]);
            else if (args[i] is "--repo" && i + 1 < args.Count) repo = args[++i];
            else if (args[i] is "--config" && i + 1 < args.Count) config = args[++i];
            else if (args[i] is "--privados" && i + 1 < args.Count) archivoPrivados = args[++i];
            else return Error(salida, $"No se entiende «{args[i]}».\n{Uso}");
        }
        if (modo is null) return Error(salida, Uso);

        try
        {
            repo = Path.GetFullPath(repo ?? Directory.GetCurrentDirectory());
            var carpetaConfig = Path.GetFullPath(config ?? Path.Combine(repo, "scripts", "datos-personales"));
            var configuracion = Configuracion.Cargar(carpetaConfig);
            var privados = Entradas(privadosEntorno);
            if (archivoPrivados is not null)
            {
                if (!File.Exists(archivoPrivados)) return Error(salida, "No existe el archivo de la lista privada.");
                privados.AddRange(Entradas(File.ReadAllText(archivoPrivados)));
            }
            if (privados.Count == 0)
                salida.WriteLine($"Aviso: sin lista privada ({VariablePrivados} o --privados): solo se buscan los patrones genéricos.");

            var raiz = modo == "carpeta" ? Path.GetFullPath(carpeta!) : repo;
            var permitidos = Path.GetRelativePath(raiz, Path.Combine(carpetaConfig, "permitidos.json")).Replace('\\', '/');
            var revision = new Revision(new Buscador(configuracion, privados, permitidos.StartsWith("../") || Path.IsPathRooted(permitidos) ? null : permitidos));
            var hallazgos = (modo switch
            {
                "arbol" => revision.Arbol(repo),
                "carpeta" => revision.Carpeta(raiz),
                _ => revision.Historial(repo)
            }).Distinct().ToList();

            foreach (var h in hallazgos) salida.WriteLine(h);
            foreach (var e in revision.Errores) salida.WriteLine(e);
            salida.WriteLine(hallazgos.Count == 0 ? "Sin datos personales." : $"{hallazgos.Count} posibles datos personales.");
            if (modo == "historial") salida.WriteLine("Historial: solo es un informe; no se ha cambiado nada.");
            return revision.Errores.Count > 0 ? 2 : modo != "historial" && hallazgos.Count > 0 ? 1 : 0;
        }
        catch (ErrorConfiguracion e)
        {
            return Error(salida, e.Message);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or DirectoryNotFoundException)
        {
            return Error(salida, "No se puede leer una de las carpetas que hay que revisar: no se ha terminado la revisión.");
        }
        catch (Exception e)
        {
            // Nunca el mensaje: puede llevar una ruta o un trozo del archivo.
            return Error(salida, $"Error inesperado ({e.GetType().Name}): no se ha terminado la revisión.");
        }
    }

    /// <summary>Las entradas de la lista privada: una por línea, sin vacías, sin comentarios (#) y de 3 letras o más.</summary>
    public static List<string> Entradas(string? texto) =>
        [.. (texto ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length >= 3 && !l.StartsWith('#'))];

    private static int Error(TextWriter salida, string mensaje)
    {
        salida.WriteLine(mensaje);
        return 2;
    }

    /// <summary>Una revisión: los hallazgos de cada modo y los archivos que no se han podido leer.</summary>
    private sealed class Revision(Buscador buscador)
    {
        public List<string> Errores { get; } = [];

        private bool Sensible(string linea) => buscador.BuscarLinea("", "", linea, 1).Any();

        public IEnumerable<Hallazgo> Arbol(string repo) =>
            Git.Lineas(repo, ["ls-files", "-z"], '\0', Sensible).Where(l => l.Length > 0).ToList()
                .SelectMany(relativa => Archivo(Path.Combine(repo, relativa), relativa));

        public IEnumerable<Hallazgo> Carpeta(string raiz)
        {
            if (!Directory.Exists(raiz)) throw new ErrorConfiguracion("No existe la carpeta que hay que revisar.");
            var opciones = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
            return Directory.EnumerateFiles(raiz, "*", opciones)
                .SelectMany(ruta => Archivo(ruta, Path.GetRelativePath(raiz, ruta).Replace('\\', '/')));
        }

        // Los enlaces simbólicos no se siguen: podrían sacar la búsqueda del repositorio. Un archivo que no se puede leer
        // no se salta en silencio: es un error (salida 2).
        // El nombre también se revisa, y nunca se escribe sin tapar.
        private List<Hallazgo> Archivo(string ruta, string relativa)
        {
            var tapada = buscador.TaparRuta(relativa);
            List<Hallazgo> hallazgos = [.. buscador.BuscarLinea(relativa, $"{tapada}:(nombre)", relativa, -1)];
            try
            {
                if (!File.Exists(ruta) || File.GetAttributes(ruta).HasFlag(FileAttributes.ReparsePoint)) return hallazgos;
                foreach (var t in Lector.Leer(ruta, relativa))
                {
                    var origen = string.Join('!', t.Origen.Split('!').Select(buscador.TaparRuta));
                    hallazgos.AddRange(t.Aviso is { } aviso ? [new Hallazgo(origen, 0, aviso, "", "")] : buscador.Buscar(relativa, origen, t.Texto, t.Binario));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or RegexMatchTimeoutException)
            {
                Errores.Add($"No se puede revisar {tapada}.");
            }
            return hallazgos;
        }

        /// <summary>
        /// Lo añadido en cada commit (las líneas «+» del diff, con su línea en el archivo nuevo) y los mensajes. Lo borrado
        /// también se añadió alguna vez, así que no hace falta mirarlo. Los binarios del historial no se leen.
        /// </summary>
        public IEnumerable<Hallazgo> Historial(string repo)
        {
            string commit = "", archivo = "";
            int linea = 0, lineaMensaje = 0;
            var enMensaje = false;
            foreach (var l in Git.Lineas(repo, ["log", "-p", "--all", "--no-color", "--no-ext-diff", "--no-textconv",
                         "--src-prefix=a/", "--dst-prefix=b/", "--format=%x00commit %h%n%B"], sensible: Sensible))
            {
                IEnumerable<Hallazgo> encontrados = [];
                if (l.StartsWith("\0commit ")) (commit, enMensaje, lineaMensaje) = (l[8..], true, 0);
                else if (l.StartsWith("diff --git ")) enMensaje = false;
                else if (enMensaje) encontrados = buscador.BuscarLinea("", $"{commit}:(mensaje)", l, ++lineaMensaje);
                else if (l.StartsWith("+++ ")) archivo = l.StartsWith("+++ b/") ? l[6..] : "";
                else if (CabeceraTrozo().Match(l) is { Success: true } trozo) linea = int.Parse(trozo.Groups["linea"].Value);
                else if (l.StartsWith('+')) encontrados = buscador.BuscarLinea(archivo, $"{commit}:{archivo}", l[1..], linea++);
                else if (l.StartsWith(' ')) linea++;
                foreach (var h in encontrados) yield return h;
            }
        }
    }
}
