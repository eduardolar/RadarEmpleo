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
        Sale con 2 si la configuración o las opciones están mal.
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
        repo = Path.GetFullPath(repo ?? Directory.GetCurrentDirectory());

        try
        {
            var configuracion = Configuracion.Cargar(config ?? Path.Combine(repo, "scripts", "datos-personales"));
            var privados = Entradas(privadosEntorno);
            if (archivoPrivados is not null)
            {
                if (!File.Exists(archivoPrivados)) return Error(salida, "No existe el archivo de la lista privada.");
                privados.AddRange(Entradas(File.ReadAllText(archivoPrivados)));
            }
            if (privados.Count == 0)
                salida.WriteLine($"Aviso: sin lista privada ({VariablePrivados} o --privados): solo se buscan los patrones genéricos.");

            var buscador = new Buscador(configuracion, privados);
            var hallazgos = (modo switch
            {
                "arbol" => Arbol(buscador, repo),
                "carpeta" => Carpeta(buscador, Path.GetFullPath(carpeta!)),
                _ => Historial(buscador, repo)
            }).Distinct().ToList();

            foreach (var h in hallazgos) salida.WriteLine(h);
            salida.WriteLine(hallazgos.Count == 0 ? "Sin datos personales." : $"{hallazgos.Count} posibles datos personales.");
            if (modo == "historial") salida.WriteLine("Historial: solo es un informe; no se ha cambiado nada.");
            return modo != "historial" && hallazgos.Count > 0 ? 1 : 0;
        }
        catch (ErrorConfiguracion e)
        {
            return Error(salida, e.Message);
        }
    }

    /// <summary>Las entradas de la lista privada: una por línea, sin vacías, sin comentarios (#) y de 3 letras o más.</summary>
    public static List<string> Entradas(string? texto) =>
        [.. (texto ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length >= 3 && !l.StartsWith('#'))];

    private static IEnumerable<Hallazgo> Arbol(Buscador buscador, string repo) =>
        Git.Lineas(repo, "ls-files", "-z")
            .SelectMany(l => l.Split('\0', StringSplitOptions.RemoveEmptyEntries)).ToList()
            .SelectMany(relativa => Archivo(buscador, Path.Combine(repo, relativa), relativa));

    private static IEnumerable<Hallazgo> Carpeta(Buscador buscador, string raiz)
    {
        if (!Directory.Exists(raiz)) throw new ErrorConfiguracion("No existe la carpeta que hay que revisar.");
        return Directory.EnumerateFiles(raiz, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .SelectMany(ruta => Archivo(buscador, ruta, Path.GetRelativePath(raiz, ruta).Replace('\\', '/')));
    }

    // Los enlaces simbólicos no se siguen: podrían sacar la búsqueda del repositorio.
    private static IEnumerable<Hallazgo> Archivo(Buscador buscador, string ruta, string relativa) =>
        !File.Exists(ruta) || File.GetAttributes(ruta).HasFlag(FileAttributes.ReparsePoint)
            ? []
            : Lector.Leer(ruta, relativa).SelectMany(t => buscador.Buscar(relativa, t.Origen, t.Texto, t.Binario));

    /// <summary>
    /// Lo añadido en cada commit (las líneas «+» del diff, con su línea en el archivo nuevo) y los mensajes. Lo borrado
    /// también se añadió alguna vez, así que no hace falta mirarlo. Los binarios del historial no se leen.
    /// </summary>
    private static IEnumerable<Hallazgo> Historial(Buscador buscador, string repo)
    {
        string commit = "", archivo = "";
        int linea = 0, lineaMensaje = 0;
        var enMensaje = false;
        foreach (var l in Git.Lineas(repo, "log", "-p", "--all", "--no-color", "--no-ext-diff", "--no-textconv",
                     "--src-prefix=a/", "--dst-prefix=b/", "--format=%x00commit %h%n%B"))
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

    private static int Error(TextWriter salida, string mensaje)
    {
        salida.WriteLine(mensaje);
        return 2;
    }
}
