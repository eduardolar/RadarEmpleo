using System.Text;
using System.Text.RegularExpressions;

namespace RadarEmpleo.ComprobarDatosPersonales;

/// <summary>
/// La consola: lee las opciones, elige los archivos según el modo y escribe los hallazgos tapados. Nunca escribe en el
/// repositorio ni en la carpeta que revisa.
/// </summary>
public static partial class Consola
{
    public const string VariablePrivados = "DATOS_PERSONALES_PRIVADOS";

    /// <summary>Sin decir cuántas: en el log público del CI, eso ya diría algo de la lista.</summary>
    public static readonly string AvisoCifrasCortas =
        $"Aviso: hay entradas de la lista privada que son solo cifras y tienen menos de {Buscador.MinimoCifras}: no se buscan.";

    /// <summary>Dónde está <c>permitidos.json</c> dentro del repositorio.</summary>
    public const string PermitidosDelRepo = "scripts/datos-personales/permitidos.json";

    public const string Uso = """
        Comprobador de datos personales.
          arbol                 los archivos de git ls-files (sale con 1 si encuentra algo)
          carpeta <ruta>        todos los archivos de una carpeta, también los binarios y la .db (sale con 1 si encuentra algo)
          historial             lo añadido en git log -p --all, los mensajes, las rutas y los blobs binarios: solo informa (sale con 0)
          historial --rango <base>..<head>
                                lo mismo, solo con los commits de ese rango (los de un PR): sale con 1 si encuentra algo
        Opcionales:
          --repo <ruta>         el repositorio (por defecto, la carpeta actual)
          --config <carpeta>    patrones.json y permitidos.json (por defecto, <repo>/scripts/datos-personales)
          --privados <archivo>  la lista privada, una entrada por línea (también en la variable DATOS_PERSONALES_PRIVADOS)
        Sale con 2 si la configuración o las opciones están mal, o si algún archivo no se ha podido revisar.
        """;

    public const string FinHistorial = "Historial: solo es un informe; no se ha cambiado nada. Para que entren los PR, antes: " +
        "git fetch origin \"+refs/pull/*/head:refs/remotes/origin/pr/*\"";

    // «@@ -1,2 +3,4 @@» (o «@@@ -1,2 -1,2 +3,4 @@@» en una fusión): la línea nueva donde empieza el trozo.
    [GeneratedRegex(@"^(?<arrobas>@{2,}) (?:-[0-9,]+ )+\+(?<linea>[0-9]+)")]
    private static partial Regex CabeceraTrozo();

    // «index <viejo>..<nuevo>» (o «index <a>,<b>..<nuevo>» en una fusión, con --cc): el blob nuevo del archivo.
    [GeneratedRegex(@"^index [0-9a-f]+(?:,[0-9a-f]+)*\.\.(?<nuevo>[0-9a-f]+)")]
    private static partial Regex IndiceDelDiff();

    // «<base>..<head>»: cada lado empieza por una letra o cifra y no lleva «..» dentro.
    [GeneratedRegex(@"^([0-9A-Za-z][0-9A-Za-z_/-]*(?:\.[0-9A-Za-z_/-]+)*)\.\.([0-9A-Za-z][0-9A-Za-z_/-]*(?:\.[0-9A-Za-z_/-]+)*)$")]
    private static partial Regex Rango();

    private enum Parte { Mensaje, Cabecera, Trozo }

    public static int Ejecutar(IReadOnlyList<string> args, TextWriter salida, string? privadosEntorno)
    {
        string? modo = null, carpeta = null, repo = null, config = null, archivoPrivados = null, rango = null;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] is "arbol" or "historial" && modo is null) modo = args[i];
            else if (args[i] is "carpeta" && modo is null && i + 1 < args.Count) (modo, carpeta) = ("carpeta", args[++i]);
            else if (args[i] is "--repo" && i + 1 < args.Count) repo = args[++i];
            else if (args[i] is "--config" && i + 1 < args.Count) config = args[++i];
            else if (args[i] is "--privados" && i + 1 < args.Count) archivoPrivados = args[++i];
            else if (args[i] is "--rango" && i + 1 < args.Count) rango = args[++i];
            else return Error(salida, $"No se entiende «{args[i]}».\n{Uso}");
        }
        if (modo is null) return Error(salida, Uso);
        // Solo «<base>..<head>» con nombres o hashes: nada que git pueda tomar por una opción.
        if (rango is not null && (modo != "historial" || !Rango().IsMatch(rango)))
            return Error(salida, $"«--rango» solo va con «historial» y es «<base>..<head>».\n{Uso}");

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
            // El permitidos.json en uso, si está dentro de lo que se revisa. Con la configuración de fuera (en el CI, la de
            // la rama base), el del repositorio: ahí sus textos solo valen si también están en la configuración en uso.
            string? permitidos = Path.GetRelativePath(raiz, Path.Combine(carpetaConfig, "permitidos.json")).Replace('\\', '/');
            if (permitidos.StartsWith("../") || Path.IsPathRooted(permitidos)) permitidos = modo == "carpeta" ? null : PermitidosDelRepo;
            var buscador = new Buscador(configuracion, privados, permitidos);
            if (buscador.PrivadosCortos > 0)
                salida.WriteLine(AvisoCifrasCortas);
            var revision = new Revision(buscador);
            var hallazgos = (modo switch
            {
                "arbol" => revision.Arbol(repo),
                "carpeta" => revision.Carpeta(raiz),
                _ => revision.Historial(repo, rango)
            }).Distinct().ToList();

            foreach (var h in hallazgos) salida.WriteLine(h);
            foreach (var e in revision.Errores) salida.WriteLine(e);
            salida.WriteLine(hallazgos.Count == 0 ? "Sin datos personales." : $"{hallazgos.Count} posibles datos personales.");
            var informe = modo == "historial" && rango is null;
            if (informe) salida.WriteLine(FinHistorial);
            return revision.Errores.Count > 0 ? 2 : !informe && hallazgos.Count > 0 ? 1 : 0;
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
        // Los blobs que el diff del historial ha dado como binarios (también un texto marcado con -diff o binary en
        // .gitattributes): se leen aparte aunque sean texto. Por su hash y no por su ruta: si luego se renombra, sigue igual.
        private readonly HashSet<string> _binariosDelDiff = [];

        public List<string> Errores { get; } = [];

        private bool Sensible(string linea) => buscador.BuscarLinea("", "", linea, 1).Any();

        /// <summary>
        /// Lo que hay en el índice de git (lo que se sube), leído con <c>git cat-file --batch</c> y no de la copia de trabajo:
        /// un <c>working-tree-encoding</c> o un filtro de <c>.gitattributes</c> cambian lo que hay en el disco, pero no el
        /// blob. De un enlace simbólico (120000) se revisa su destino, que es su blob. Un submódulo (160000) no tiene blob.
        /// </summary>
        public IEnumerable<Hallazgo> Arbol(string repo)
        {
            // Por ruta, en el orden de git: primero lo del nombre y luego lo de dentro.
            var porRuta = new Dictionary<string, List<Hallazgo>>(StringComparer.Ordinal);
            var porObjeto = new Dictionary<string, List<(string Modo, string Ruta)>>();
            // «<modo> <objeto> <etapa>\t<ruta>». En un conflicto la misma ruta sale en varias etapas: todas se revisan.
            foreach (var l in Git.Lineas(repo, ["ls-files", "-s", "-z"], '\0', Sensible))
            {
                if (l.IndexOf('\t') is not (> 0 and var tab)) continue;
                var cabecera = l[..tab].Split(' ');
                var ruta = l[(tab + 1)..];
                if (!porRuta.ContainsKey(ruta)) porRuta[ruta] = [.. buscador.BuscarLinea(ruta, $"{buscador.TaparRuta(ruta)}:(nombre)", ruta, -1)];
                if (cabecera.Length < 2 || cabecera[0] == "160000") continue;
                if (!porObjeto.TryGetValue(cabecera[1], out var rutas)) porObjeto[cabecera[1]] = rutas = [];
                rutas.Add((cabecera[0], ruta));
            }
            foreach (var (objeto, contenido) in Git.Blobs(repo, [.. porObjeto.Keys], Lector.TopeTotal, Sensible))
            {
                foreach (var (modo, ruta) in porObjeto[objeto].Distinct())
                {
                    porRuta[ruta].AddRange(contenido is null
                        ? Textos(ruta, [new TextoArchivo(ruta, "", true, Lector.AvisoIncompleto)])
                        : modo == "120000"
                            ? buscador.Buscar(ruta, buscador.TaparRuta(ruta), Encoding.UTF8.GetString(contenido), binario: false)
                            : Textos(ruta, Lector.Contenido(ruta, contenido)));
                }
            }
            return porRuta.Values.SelectMany(h => h);
        }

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
                hallazgos.AddRange(Textos(relativa, Lector.Leer(ruta, relativa)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or RegexMatchTimeoutException)
            {
                Errores.Add($"No se puede revisar {tapada}.");
            }
            return hallazgos;
        }

        // Cada trozo con su origen tapado (también los nombres de las entradas de un zip, que se buscan como «(nombre)»). Un
        // aviso se puede permitir en permitidos.json como cualquier texto (por ejemplo, un PDF de ejemplo ya revisado a mano).
        private List<Hallazgo> Textos(string relativa, IEnumerable<TextoArchivo> textos) =>
        [
            .. textos.SelectMany(t =>
            {
                var origen = string.Join('!', t.Origen.Split('!').Select(buscador.TaparRuta));
                return t.Aviso is { } aviso
                    ? buscador.EstaPermitido(relativa, aviso) ? [] : [new Hallazgo(origen, 0, aviso, "", aviso)]
                    : t.Nombre ? buscador.BuscarLinea(relativa, $"{origen}:(nombre)", t.Texto, -1)
                    : buscador.Buscar(relativa, origen, t.Texto, t.Binario);
            })
        ];

        // Todas las rutas que ha tenido el repositorio, una vez cada una.
        private IEnumerable<Hallazgo> NombresDelHistorial(string repo, string commits) =>
            Git.Lineas(repo, ["log", commits, "--format=", "--name-only", "-z", "-c"], '\0', Sensible)
                .Select(r => r.Trim('\n')).Where(r => r.Length > 0).Distinct().ToList()
                .SelectMany(r => buscador.BuscarLinea(r, $"{buscador.TaparRuta(r)}:(nombre)", r, -1));

        /// <summary>
        /// Los blobs del historial cuyo texto no da el diff (binarios, zips, PDF, textos que no son UTF-8 y punteros LFS),
        /// leídos como en el árbol, con la ruta con la que se vieron por primera vez.
        /// </summary>
        private IEnumerable<Hallazgo> BlobsDelHistorial(string repo, string commits)
        {
            var rutas = new Dictionary<string, string>();
            foreach (var l in Git.Lineas(repo, ["rev-list", "--objects", commits], sensible: Sensible))
                if (l.IndexOf(' ') is var espacio and > 0 && espacio < l.Length - 1) rutas.TryAdd(l[..espacio], l[(espacio + 1)..]);
            foreach (var (objeto, contenido) in Git.Blobs(repo, [.. rutas.Keys], Lector.TopeTotal, Sensible))
            {
                var ruta = rutas[objeto];
                var origen = $"{objeto[..7]}:{ruta}";
                if (contenido is null) yield return new Hallazgo($"{objeto[..7]}:{buscador.TaparRuta(ruta)}", 0, Lector.AvisoIncompleto, "", objeto);
                else if (!Lector.LoDaElDiff(contenido) || _binariosDelDiff.Contains(objeto))
                    foreach (var h in Textos(ruta, Lector.Contenido(origen, contenido))) yield return h;
            }
        }

        /// <summary>
        /// Lo añadido en cada commit (las líneas con «+» del diff, con su línea en el archivo nuevo; en las fusiones, lo que
        /// difiere de todos los padres, con --cc), los mensajes, todas las rutas y los blobs que el diff no enseña. Lo
        /// borrado también se añadió alguna vez, así que no hace falta mirarlo.
        /// </summary>
        /// <param name="rango">«<c>base..head</c>»: solo los commits de head que no están en base (los de un PR), con sus
        /// mensajes y sus blobs nuevos o cambiados. Null: todas las ramas.</param>
        public IEnumerable<Hallazgo> Historial(string repo, string? rango)
        {
            var commits = rango ?? "--all";
            return Diffs(repo, commits).Concat(NombresDelHistorial(repo, commits)).Concat(BlobsDelHistorial(repo, commits));
        }

        private IEnumerable<Hallazgo> Diffs(string repo, string commits)
        {
            string commit = "", archivo = "", origen = "", blob = "";
            int linea = 0, lineaMensaje = 0, padres = 1;
            var parte = Parte.Mensaje;
            // Los mensajes van sangrados un espacio (%w): así ninguna de sus líneas se confunde con un «diff ».
            foreach (var l in Git.Lineas(repo, ["log", "-p", "--cc", "--full-index", commits, "--no-color", "--no-ext-diff", "--no-textconv",
                         "--src-prefix=a/", "--dst-prefix=b/", "--format=%x01commit %h%n%w(0,1,1)%B"], sensible: Sensible))
            {
                IEnumerable<Hallazgo> encontrados = [];
                // El marcador va con \x01 y no con \0: git corta en el \0 lo que formatea con %w.
                if (l.StartsWith("\u0001commit ")) (commit, lineaMensaje, parte) = (l[8..], 0, Parte.Mensaje);
                else if (l.StartsWith("diff ")) (parte, blob) = (Parte.Cabecera, "");
                else if (parte == Parte.Mensaje) encontrados = buscador.BuscarLinea("", $"{commit}:(mensaje)", l.StartsWith(' ') ? l[1..] : l, ++lineaMensaje);
                else if (parte == Parte.Cabecera && IndiceDelDiff().Match(l) is { Success: true } indice) blob = indice.Groups["nuevo"].Value;
                else if (parte == Parte.Cabecera && l.StartsWith("Binary files ") && blob.Length > 0) _binariosDelDiff.Add(blob);
                else if (CabeceraTrozo().Match(l) is { Success: true } trozo)
                {
                    (padres, linea, parte) = (trozo.Groups["arrobas"].Length - 1, int.Parse(trozo.Groups["linea"].Value), Parte.Trozo);
                }
                else if (parte == Parte.Cabecera && l.StartsWith("+++ "))
                {
                    // «+++ » solo es la ruta en la cabecera: dentro de un trozo es una línea añadida que empieza por «++ ».
                    archivo = l.StartsWith("+++ b/") ? l[6..].TrimEnd('\t') : ""; // git añade un tabulador si hay espacios
                    origen = $"{commit}:{buscador.TaparRuta(archivo)}";
                }
                else if (parte == Parte.Trozo && l.Length >= padres && !l.StartsWith('\\'))
                {
                    var prefijo = l[..padres];
                    if (prefijo.Contains('+')) encontrados = buscador.BuscarLinea(archivo, origen, l[padres..], linea);
                    if (!prefijo.Contains('-')) linea++;
                }
                foreach (var h in encontrados) yield return h;
            }
        }
    }
}
