using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Services.Demo;

/// <summary>Lo que necesitan el preparador y el sembrador de la demo. Va aparte de las opciones de la API (Services no la referencia).</summary>
/// <param name="EsDemo">Si la app va en modo Demo. Con false (Local) no se prepara ni se siembra nada, nunca.</param>
/// <param name="CarpetaCurriculum">La Curriculum de la demo. Se vuelve a validar en cada resembrado (<see cref="RutasProtegidas.EsCurriculumDeLaDemo"/>).</param>
/// <param name="CarpetaDatosEjemplo">De dónde se copian los datos inventados: <see cref="DatosEjemploJuntoAlEjecutable"/>.</param>
/// <param name="RutaBaseDatos">La BD de la demo, con la ruta completa: la Curriculum tiene que estar junto a ella (o en el temporal).</param>
public sealed record OpcionesDemo(bool EsDemo, string? CarpetaCurriculum, string CarpetaDatosEjemplo, string RutaBaseDatos)
{
    /// <summary>La copia de <c>datos-ejemplo</c> que acompaña a la API y a la consola de la demo.</summary>
    public static string DatosEjemploJuntoAlEjecutable => Path.Combine(AppContext.BaseDirectory, "datos-ejemplo");
}

/// <summary>
/// Prepara la Curriculum de la demo como una copia limpia de <c>datos-ejemplo</c>: el registro y el perfil con sus nombres
/// de verdad, los CV y los rastreos de ejemplo, y las carpetas de esta semana y de la anterior. La nueva se construye aparte,
/// en una carpeta hermana (<see cref="CarpetaNueva"/>), sin pisar nada y sin enlaces, y solo después se cambia por la vieja:
/// un visitante nunca ve una carpeta a medias y nada se escribe a través de un enlace que ya estuviera (B1). La carpeta lleva
/// la marca <see cref="Marca"/> con el id de la demo, que también se guarda junto a su BD (<see cref="ArchivoId"/>) (B2):
/// solo se borra una carpeta que lleve ese id, y la marca se borra la última. En cada resembrado se repite la comprobación
/// de la API de que la Curriculum es de la demo.
/// </summary>
public sealed class PreparadorCarpetaDemo(OpcionesDemo opciones, ILogger<PreparadorCarpetaDemo>? registro = null)
{
    /// <summary>
    /// El archivo que dice que la carpeta es de la demo. Dentro va el id aleatorio de la demo (<see cref="ArchivoId"/>), ni
    /// la ruta ni nada que salga de ella: la demo generada se publica y la ruta llevaría el nombre del usuario.
    /// </summary>
    public const string Marca = ".radar-demo";

    /// <summary>
    /// El id de la demo, junto a su BD (fuera de la Curriculum): un id aleatorio que se crea la primera vez. Una Curriculum de
    /// la demo copiada o movida junto a otra BD lleva otro id y no se borra.
    /// </summary>
    public const string ArchivoId = ".radar-demo-id";

    public const string MensajeSinMarca =
        "La carpeta Curriculum de la demo tiene archivos pero no es de la demo (le falta la marca .radar-demo): no se toca y la demo no arranca.";
    public const string MensajeMarcaDeOtraCarpeta =
        "La carpeta Curriculum de la demo lleva la marca de otra demo (se ha copiado o movido): no se toca y la demo no arranca.";
    public const string MensajeEnlace =
        "En la carpeta de la demo o en datos-ejemplo hay un enlace (simbólico, junction o duro): la demo solo trabaja con copias y no arranca.";
    public const string MensajeCurriculumAjena =
        "La carpeta Curriculum de la demo tiene que estar junto a su base de datos o en el temporal, sin enlaces por el camino: no se toca y la demo no arranca.";
    public const string MensajeLocal = "La demo solo se prepara y se siembra en modo Demo: en Local nunca se borra ni se rellena nada.";
    public const string MensajeIdRoto =
        "El id de la demo (.radar-demo-id, junto a su base de datos) no es válido: no se toca la carpeta y la demo no arranca.";
    public const string MensajeSinProc =
        "La demo comprueba dónde queda cada archivo que escribe y este sistema no lo dice (falta /proc/self/fd): no se escribe nada y la demo no arranca.";
    public const string MensajeSinDeshacer =
        "No se ha podido cambiar la carpeta Curriculum de la demo por la nueva ni dejar la de antes en su sitio.";

    /// <summary>El CV inventado de <c>datos-ejemplo</c> del que salen los de las candidaturas de la demo.</summary>
    public const string CvDeEjemplo = "Candidaturas/Semana 2026-11-02 (2 - 8 nov)/CV_Ejemplo_Persona_NET_EmpresaEjemplo.pdf";

    private const string TextoMarca =
        "Carpeta de la demo de RadarEmpleo, con datos inventados. La demo la borra y la vuelve a crear cada hora. Id de la demo:";

    private const string SufijoNueva = ".nueva-", SufijoBorrando = ".borrando-";

    private readonly ILogger<PreparadorCarpetaDemo>? _registro = registro;

    /// <summary>Solo para los tests: se llama justo después de apartar la carpeta vieja y antes de poner la nueva.</summary>
    internal Action? AlApartarLaVieja { get; init; }

    /// <summary>La Curriculum de la demo, con la ruta completa y sin barra al final.</summary>
    /// <exception cref="InvalidOperationException">No está configurada.</exception>
    public string Carpeta => string.IsNullOrWhiteSpace(opciones.CarpetaCurriculum)
        ? throw new InvalidOperationException(MensajeCurriculumAjena)
        : Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.ExpandEnvironmentVariables(opciones.CarpetaCurriculum.Trim())));

    /// <summary>
    /// Construye aparte la Curriculum del día <paramref name="hoy"/> de Madrid (el registro, con fecha
    /// <paramref name="ahoraUtc"/>, de la que sale el año de sus «DD/MM»). Antes comprueba que es la demo, que la carpeta es
    /// de la demo y que la de ahora se podrá retirar, así una carpeta ajena falla sin crear nada.
    /// </summary>
    /// <exception cref="InvalidOperationException">No es la demo, la carpeta no es de la demo o hay un enlace.</exception>
    public CarpetaNueva Construir(DateOnly hoy, DateTime ahoraUtc)
    {
        if (!opciones.EsDemo) throw new InvalidOperationException(MensajeLocal);
        var destino = Carpeta;
        if (!RutasProtegidas.EsCurriculumDeLaDemo(destino, opciones.RutaBaseDatos)) throw new InvalidOperationException(MensajeCurriculumAjena);
        var origen = Path.GetFullPath(opciones.CarpetaDatosEjemplo);
        ExigirSinEnlaces(origen);
        var id = IdDeLaDemo();
        ExigirRetirable(destino, id);
        LimpiarRestos(destino, id);

        var nueva = new CarpetaNueva(this, origen, destino + SufijoNueva + Guid.NewGuid().ToString("N"), destino, id);
        try
        {
            // La marca va antes que nada: una copia cortada a medias se reconoce y se limpia en el siguiente resembrado.
            Directory.CreateDirectory(nueva.Ruta);
            nueva.Escribir(Marca, $"{TextoMarca}\n{id}\n");
            nueva.CopiarDeEjemplo("registro-ejemplo.md", RutasCurriculum.ArchivoRegistro, ahoraUtc);
            nueva.CopiarDeEjemplo("perfil-ejemplo.md", RutasCurriculum.ArchivoPerfil);
            foreach (var carpeta in new[] { RutasCurriculum.CarpetaCandidaturas, RutasCurriculum.CarpetaInformesRastreo })
            {
                foreach (var archivo in Directory.GetFiles(Path.Combine(origen, carpeta), "*", SearchOption.AllDirectories))
                    nueva.CopiarDeEjemplo(Path.GetRelativePath(origen, archivo), Path.GetRelativePath(origen, archivo));
            }
            foreach (var dia in new[] { hoy, hoy.AddDays(-7) })
                nueva.CrearCarpeta(Path.Combine(RutasCurriculum.CarpetaCandidaturas, CarpetasSemana.Nombre(dia)));
            return nueva;
        }
        catch
        {
            nueva.Dispose();
            throw;
        }
    }

    /// <summary>El id de la demo de junto a su BD; la primera vez se crea, sin pisar uno que ya estuviera.</summary>
    private string IdDeLaDemo()
    {
        var archivo = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(opciones.RutaBaseDatos))!, ArchivoId);
        try
        {
            using var escritor = new StreamWriter(new FileStream(archivo, FileMode.CreateNew, FileAccess.Write));
            escritor.Write(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)));
        }
        catch (IOException) when (File.Exists(archivo))
        {
            // Ya estaba: vale el de antes.
        }
        if (EsEnlace(new FileInfo(archivo))) throw new InvalidOperationException(MensajeEnlace);
        var id = File.ReadAllText(archivo).Trim();
        if (id.Length != 32 || !id.All(char.IsAsciiHexDigitLower)) throw new InvalidOperationException(MensajeIdRoto);
        return id;
    }

    /// <summary>
    /// Se puede retirar la carpeta: no existe, está vacía o es de la demo (con su marca, con el id <paramref name="id"/> y
    /// sin enlaces). Devuelve si existe.
    /// </summary>
    private static bool ExigirRetirable(string carpeta, string id)
    {
        if (File.Exists(carpeta)) throw new InvalidOperationException(MensajeSinMarca);
        var raiz = new DirectoryInfo(carpeta);
        if (!raiz.Exists) return false;
        if (IdentidadArchivo.EsEnlace(raiz)) throw new InvalidOperationException(MensajeEnlace);
        if (!raiz.EnumerateFileSystemInfos("*", Todo(recursivo: false)).Any()) return true;
        ExigirMarca(carpeta, id);
        ExigirSinEnlaces(carpeta);
        return true;
    }

    private static void ExigirMarca(string carpeta, string id)
    {
        var marca = Path.Combine(carpeta, Marca);
        if (!File.Exists(marca)) throw new InvalidOperationException(MensajeSinMarca);
        var suya = File.ReadAllLines(marca).LastOrDefault(linea => linea.Length > 0);
        if (!string.Equals(suya, id, StringComparison.Ordinal)) throw new InvalidOperationException(MensajeMarcaDeOtraCarpeta);
    }

    /// <summary>
    /// Cambia la carpeta de ahora por <paramref name="nueva"/>: la vieja se renombra, la nueva ocupa su sitio y después se
    /// borra la vieja, otra vez comprobada. Si la vieja no se puede renombrar (un archivo abierto), queda como estaba; si la
    /// nueva no puede ocupar su sitio, la vieja vuelve a él.
    /// </summary>
    /// <exception cref="AggregateException">La nueva no ha podido ocupar su sitio ni la vieja volver: primero, el fallo
    /// de la nueva.</exception>
    private void Publicar(CarpetaNueva nueva)
    {
        ExigirSinEnlaces(nueva.Ruta);
        if (!ExigirRetirable(nueva.Destino, nueva.Id))
        {
            Directory.Move(nueva.Ruta, nueva.Destino);
            return;
        }
        if (!File.Exists(Path.Combine(nueva.Destino, Marca)))
        {
            // Vacía: sin recursivo, así no se borra nada que haya aparecido entre medias.
            Directory.Delete(nueva.Destino);
            Directory.Move(nueva.Ruta, nueva.Destino);
            return;
        }
        var borrando = nueva.Destino + SufijoBorrando + Guid.NewGuid().ToString("N");
        Directory.Move(nueva.Destino, borrando);
        try
        {
            AlApartarLaVieja?.Invoke();
            Directory.Move(nueva.Ruta, nueva.Destino);
        }
        catch (Exception error)
        {
            Devolver(borrando, nueva.Destino, error);
            throw;
        }
        try
        {
            Retirar(borrando, nueva.Id);
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // La demo ya tiene la carpeta nueva: lo que quede de la vieja lo intenta limpiar el siguiente resembrado.
            _registro?.LogWarning("No se ha podido borrar la Curriculum anterior de la demo ({Fallo}); se reintenta en el siguiente resembrado.",
                error.GetType().Name);
        }
    }

    /// <summary>
    /// Vuelve a poner la carpeta vieja en su sitio después de que la nueva no haya podido ocuparlo. Si entre medias ha
    /// aparecido una carpeta vacía en su sitio, se quita (sin recursivo: nada que tenga dentro se borra).
    /// </summary>
    private static void Devolver(string borrando, string destino, Exception original)
    {
        try
        {
            if (Directory.Exists(destino) && !Directory.EnumerateFileSystemEntries(destino).Any()) Directory.Delete(destino);
            Directory.Move(borrando, destino);
        }
        catch (Exception deshacer)
        {
            throw new AggregateException(MensajeSinDeshacer, original, deshacer);
        }
    }

    /// <summary>
    /// Borra una carpeta de la demo que no está en su sitio, después de comprobar otra vez que no es un enlace, que lleva la
    /// marca con el id <paramref name="id"/> y que no tiene enlaces dentro. La marca, la última.
    /// </summary>
    private static void Retirar(string carpeta, string id)
    {
        var raiz = new DirectoryInfo(carpeta);
        if (IdentidadArchivo.EsEnlace(raiz)) throw new InvalidOperationException(MensajeEnlace);
        ExigirMarca(carpeta, id);
        ExigirSinEnlaces(carpeta);
        foreach (var entrada in raiz.EnumerateFileSystemInfos("*", Todo(recursivo: false)).ToList())
        {
            if (entrada is DirectoryInfo subcarpeta) subcarpeta.Delete(recursive: true);
            else if (!entrada.Name.Equals(Marca, StringComparison.Ordinal)) entrada.Delete();
        }
        File.Delete(Path.Combine(carpeta, Marca));
        raiz.Delete();
    }

    /// <summary>
    /// Las carpetas nuevas o viejas que dejó un resembrado cortado, si son de esta demo. Las demás (sin marca, con la de
    /// otra demo o enlaces) no se tocan, y se dice en el log que quedan.
    /// </summary>
    private void LimpiarRestos(string destino, string id)
    {
        var padre = Path.GetDirectoryName(destino);
        if (padre is null || !Directory.Exists(padre)) return;
        var nombre = Path.GetFileName(destino);
        foreach (var resto in Directory.EnumerateDirectories(padre, nombre + ".*"))
        {
            var suyo = Path.GetFileName(resto);
            if (!suyo.StartsWith(nombre + SufijoNueva, StringComparison.Ordinal) && !suyo.StartsWith(nombre + SufijoBorrando, StringComparison.Ordinal))
                continue;
            try
            {
                Retirar(resto, id);
            }
            catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                _registro?.LogWarning("Queda un resto de un resembrado anterior que no se puede limpiar ({Fallo}): se deja como está.",
                    error.GetType().Name);
            }
        }
    }

    /// <summary>Ni la carpeta ni nada de lo que tiene dentro es un enlace simbólico, una junction o un enlace duro.</summary>
    private static void ExigirSinEnlaces(string carpeta)
    {
        var raiz = new DirectoryInfo(carpeta);
        if (EsEnlace(raiz) || raiz.EnumerateFileSystemInfos("*", Todo(recursivo: true)).Any(EsEnlace))
            throw new InvalidOperationException(MensajeEnlace);
    }

    /// <summary>
    /// Un enlace simbólico o una junction, o un archivo con más de un nombre en el disco (enlace duro). Los enlaces duros
    /// solo se pueden contar en Windows (<see cref="IdentidadArchivo"/>); en Linux la demo sale de la imagen.
    /// </summary>
    private static bool EsEnlace(FileSystemInfo info) =>
        IdentidadArchivo.EsEnlace(info) || (info is FileInfo && IdentidadArchivo.Leer(info.FullName) is { Enlaces: > 1 });

    /// <summary>Todos los archivos, también los ocultos y los de sistema, y un error si alguno no se puede leer.</summary>
    private static EnumerationOptions Todo(bool recursivo) =>
        new() { RecurseSubdirectories = recursivo, AttributesToSkip = 0, IgnoreInaccessible = false };

    /// <summary>
    /// La Curriculum nueva mientras se construye, en una carpeta hermana de la de verdad. Todo se crea sin pisar nada
    /// (<see cref="FileMode.CreateNew"/>), cada subcarpeta se comprueba al crearla y cada archivo, ya abierto y antes de
    /// escribir, por dónde ha quedado de verdad: si alguien cambia una carpeta por un enlace, no se escribe nada a través
    /// de él. Si no se publica, al desecharla se borra.
    /// </summary>
    public sealed class CarpetaNueva : IDisposable
    {
        private readonly PreparadorCarpetaDemo _preparador;
        private readonly string _datosEjemplo;
        private bool _publicada;
        private string? _rutaReal;

        internal CarpetaNueva(PreparadorCarpetaDemo preparador, string datosEjemplo, string ruta, string destino, string id)
        {
            _preparador = preparador;
            _datosEjemplo = datosEjemplo;
            Ruta = ruta;
            Destino = destino;
            Id = id;
        }

        /// <summary>Dónde se está construyendo.</summary>
        public string Ruta { get; }

        internal string Destino { get; }
        internal string Id { get; }

        /// <summary>
        /// Copia un archivo de <c>datos-ejemplo</c> (ruta relativa) a la carpeta nueva, sin pisar nada, y le pone la fecha
        /// <paramref name="fechaUtc"/> si la hay.
        /// </summary>
        public void CopiarDeEjemplo(string rutaEjemplo, string rutaDestino, DateTime? fechaUtc = null)
        {
            using var origen = new FileStream(Path.Combine(_datosEjemplo, rutaEjemplo), FileMode.Open, FileAccess.Read, FileShare.Read);
            using var destino = CrearArchivo(rutaDestino);
            origen.CopyTo(destino);
            destino.Flush();
            if (fechaUtc is { } fecha) File.SetLastWriteTimeUtc(destino.SafeFileHandle, fecha);
        }

        /// <summary>Escribe un archivo nuevo en la carpeta nueva (ruta relativa), sin pisar nada.</summary>
        public void Escribir(string rutaDestino, string texto)
        {
            using var escritor = new StreamWriter(CrearArchivo(rutaDestino));
            escritor.Write(texto);
        }

        /// <summary>
        /// Crea el archivo (sin pisar nada) y, ya abierto y antes de escribir nada, comprueba dónde ha quedado de verdad: si
        /// entre medias han cambiado una carpeta por un enlace y ha caído fuera de la carpeta nueva, no se escribe en él.
        /// </summary>
        /// <exception cref="InvalidOperationException">El archivo ha quedado fuera de la carpeta nueva.</exception>
        private FileStream CrearArchivo(string rutaRelativa)
        {
            var flujo = new FileStream(PrepararArchivo(rutaRelativa), FileMode.CreateNew, FileAccess.Write);
            try
            {
                _rutaReal ??= RutaRealCarpeta(Ruta);
                if (!RutaRealArchivo(flujo).StartsWith(_rutaReal + Path.DirectorySeparatorChar,
                        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                {
                    // Vacío y creado por esta clase: no se borra (por su ruta se podría acabar borrando otro).
                    _preparador._registro?.LogWarning("Un archivo de la demo ha caído fuera de su carpeta por un enlace: se deja vacío y la demo no sigue.");
                    throw new InvalidOperationException(MensajeEnlace);
                }
                return flujo;
            }
            catch
            {
                flujo.Dispose();
                throw;
            }
        }

        /// <summary>La ruta real de la carpeta, con el mismo criterio que <see cref="RutaRealArchivo"/>.</summary>
        private static string RutaRealCarpeta(string carpeta) =>
            OperatingSystem.IsWindows() ? ArchivosWindows.RutaFinalCarpeta(carpeta) : RutasProtegidas.RutaReal(carpeta);

        /// <summary>
        /// Dónde está de verdad un archivo abierto: en Windows, por su manejador; en Linux, por <c>/proc/self/fd</c>. Si el
        /// sistema no lo dice, falla: sin saberlo no se escribe.
        /// </summary>
        /// <exception cref="InvalidOperationException">No hay <c>/proc/self/fd</c> (ni es Windows).</exception>
        private static string RutaRealArchivo(FileStream flujo)
        {
            if (OperatingSystem.IsWindows()) return ArchivosWindows.RutaFinal(flujo.SafeFileHandle);
            var descriptor = new FileInfo($"/proc/self/fd/{flujo.SafeFileHandle.DangerousGetHandle()}");
            return (descriptor.Exists ? descriptor.LinkTarget : null) ?? throw new InvalidOperationException(MensajeSinProc);
        }

        /// <summary>
        /// Crea una subcarpeta (ruta relativa) nivel a nivel y comprueba cada nivel justo después de crearlo: tiene que
        /// seguir dentro de la carpeta nueva y sin enlaces por el camino. Devuelve su ruta completa.
        /// </summary>
        /// <exception cref="InvalidOperationException">Un nivel es un enlace o la ruta sale de la carpeta nueva.</exception>
        internal string CrearCarpeta(string rutaRelativa)
        {
            var completa = Path.GetFullPath(Path.Combine(Ruta, rutaRelativa));
            var relativa = Path.GetRelativePath(Ruta, completa);
            if (relativa == ".") return ExigirDentro(Ruta);
            if (relativa == ".." || relativa.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(relativa))
                throw new InvalidOperationException(MensajeEnlace);
            var actual = ExigirDentro(Ruta);
            foreach (var parte in relativa.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                actual = Path.Combine(actual, parte);
                Directory.CreateDirectory(actual);
                ExigirDentro(actual);
            }
            return actual;
        }

        /// <summary>La carpeta del archivo, creada y comprobada (<see cref="CrearCarpeta"/>), y la ruta completa del archivo.</summary>
        private string PrepararArchivo(string rutaRelativa)
        {
            var archivo = Path.GetFullPath(Path.Combine(Ruta, rutaRelativa));
            var carpeta = CrearCarpeta(Path.GetRelativePath(Ruta, Path.GetDirectoryName(archivo)!));
            return Path.Combine(carpeta, Path.GetFileName(archivo));
        }

        /// <summary>La carpeta nueva, o algo dentro de ella, no es un enlace ni hay ninguno entre las dos.</summary>
        private string ExigirDentro(string carpeta)
        {
            if (IdentidadArchivo.EsEnlace(new DirectoryInfo(carpeta))
                || (carpeta != Ruta && !RutasTemporales.EstaBajo(carpeta, Ruta)))
                throw new InvalidOperationException(MensajeEnlace);
            return carpeta;
        }

        /// <summary>Comprueba que no tiene enlaces y la cambia por la Curriculum de ahora.</summary>
        /// <exception cref="InvalidOperationException">Hay un enlace o la de ahora ya no es de la demo.</exception>
        /// <exception cref="AggregateException">No ha podido ocupar su sitio ni la de antes volver al suyo.</exception>
        public void Publicar()
        {
            _preparador.Publicar(this);
            _publicada = true;
        }

        /// <summary>Si no se ha publicado, la borra (con las mismas comprobaciones que la vieja).</summary>
        public void Dispose()
        {
            if (_publicada || !Directory.Exists(Ruta)) return;
            try
            {
                Retirar(Ruta, Id);
            }
            catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                _preparador._registro?.LogWarning(
                    "No se ha podido borrar una Curriculum de la demo a medias ({Fallo}); se reintenta en el siguiente resembrado.",
                    error.GetType().Name);
            }
        }
    }
}
