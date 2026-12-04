using System.Security.Cryptography;
using System.Text;
using RadarEmpleo.Domain;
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
/// la marca <see cref="Marca"/> con su ruta (B2): solo se borra una carpeta que la lleve con su misma ruta, y la marca se
/// borra la última. En cada resembrado se repite la comprobación de la API de que la Curriculum es de la demo.
/// </summary>
public sealed class PreparadorCarpetaDemo(OpcionesDemo opciones)
{
    /// <summary>
    /// El archivo que dice que la carpeta es de la demo. Dentro va la huella (SHA-256) de la ruta real de la carpeta, no la
    /// ruta: la demo generada se publica y la ruta llevaría el nombre del usuario.
    /// </summary>
    public const string Marca = ".radar-demo";

    public const string MensajeSinMarca =
        "La carpeta Curriculum de la demo tiene archivos pero no es de la demo (le falta la marca .radar-demo): no se toca y la demo no arranca.";
    public const string MensajeMarcaDeOtraCarpeta =
        "La carpeta Curriculum de la demo lleva la marca de otra carpeta (se ha copiado o movido): no se toca y la demo no arranca.";
    public const string MensajeEnlace =
        "En la carpeta de la demo o en datos-ejemplo hay un enlace (simbólico, junction o duro): la demo solo trabaja con copias y no arranca.";
    public const string MensajeCurriculumAjena =
        "La carpeta Curriculum de la demo tiene que estar junto a su base de datos o en el temporal, sin enlaces por el camino: no se toca y la demo no arranca.";
    public const string MensajeLocal = "La demo solo se prepara y se siembra en modo Demo: en Local nunca se borra ni se rellena nada.";

    /// <summary>El CV inventado de <c>datos-ejemplo</c> del que salen los de las candidaturas de la demo.</summary>
    public const string CvDeEjemplo = "Candidaturas/Semana 2026-11-02 (2 - 8 nov)/CV_Ejemplo_Persona_NET_EmpresaEjemplo.pdf";

    private const string TextoMarca =
        "Carpeta de la demo de RadarEmpleo, con datos inventados. La demo la borra y la vuelve a crear cada hora. Huella de su ruta:";

    private const string SufijoNueva = ".nueva-", SufijoBorrando = ".borrando-";

    /// <summary>La huella de una ruta para la marca: en Windows, sin distinguir mayúsculas.</summary>
    private static string Huella(string ruta) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            OperatingSystem.IsWindows() ? ruta.ToUpperInvariant() : ruta)));

    /// <summary>La Curriculum de la demo, con la ruta completa.</summary>
    /// <exception cref="InvalidOperationException">No está configurada.</exception>
    public string Carpeta => string.IsNullOrWhiteSpace(opciones.CarpetaCurriculum)
        ? throw new InvalidOperationException(MensajeCurriculumAjena)
        : Path.GetFullPath(Environment.ExpandEnvironmentVariables(opciones.CarpetaCurriculum.Trim()));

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
        var huella = Huella(RutasProtegidas.RutaReal(destino));
        ExigirRetirable(destino, huella);
        LimpiarRestos(destino, huella);

        var nueva = new CarpetaNueva(origen, destino + SufijoNueva + Guid.NewGuid().ToString("N"), destino, huella);
        try
        {
            // La marca va antes que nada: una copia cortada a medias se reconoce y se limpia en el siguiente resembrado.
            Directory.CreateDirectory(nueva.Ruta);
            nueva.Escribir(Marca, $"{TextoMarca}\n{huella}\n");
            nueva.CopiarDeEjemplo("registro-ejemplo.md", RutasCurriculum.ArchivoRegistro);
            File.SetLastWriteTimeUtc(Path.Combine(nueva.Ruta, RutasCurriculum.ArchivoRegistro), ahoraUtc);
            nueva.CopiarDeEjemplo("perfil-ejemplo.md", RutasCurriculum.ArchivoPerfil);
            foreach (var carpeta in new[] { RutasCurriculum.CarpetaCandidaturas, RutasCurriculum.CarpetaInformesRastreo })
            {
                foreach (var archivo in Directory.GetFiles(Path.Combine(origen, carpeta), "*", SearchOption.AllDirectories))
                    nueva.CopiarDeEjemplo(Path.GetRelativePath(origen, archivo), Path.GetRelativePath(origen, archivo));
            }
            foreach (var dia in new[] { hoy, hoy.AddDays(-7) })
                Directory.CreateDirectory(Path.Combine(nueva.Ruta, RutasCurriculum.CarpetaCandidaturas, CarpetasSemana.Nombre(dia)));
            return nueva;
        }
        catch
        {
            nueva.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Se puede retirar la carpeta: no existe, está vacía o es de la demo (con su marca, la huella de la marca es la de su
    /// ruta y no tiene enlaces). Devuelve si existe.
    /// </summary>
    private static bool ExigirRetirable(string carpeta, string huella)
    {
        if (File.Exists(carpeta)) throw new InvalidOperationException(MensajeSinMarca);
        var raiz = new DirectoryInfo(carpeta);
        if (!raiz.Exists) return false;
        if (IdentidadArchivo.EsEnlace(raiz)) throw new InvalidOperationException(MensajeEnlace);
        if (!raiz.EnumerateFileSystemInfos("*", Todo(recursivo: false)).Any()) return true;
        ExigirMarca(carpeta, huella);
        ExigirSinEnlaces(carpeta);
        return true;
    }

    private static void ExigirMarca(string carpeta, string huella)
    {
        var marca = Path.Combine(carpeta, Marca);
        if (!File.Exists(marca)) throw new InvalidOperationException(MensajeSinMarca);
        var suya = File.ReadAllLines(marca).LastOrDefault(linea => linea.Length > 0);
        if (!string.Equals(suya, huella, StringComparison.Ordinal)) throw new InvalidOperationException(MensajeMarcaDeOtraCarpeta);
    }

    /// <summary>
    /// Cambia la carpeta de ahora por <paramref name="nueva"/>: la vieja se renombra, la nueva ocupa su sitio y después se
    /// borra la vieja, otra vez comprobada. Si la vieja no se puede renombrar (un archivo abierto), queda como estaba.
    /// </summary>
    private static void Publicar(CarpetaNueva nueva)
    {
        ExigirSinEnlaces(nueva.Ruta);
        if (!ExigirRetirable(nueva.Destino, nueva.HuellaMarca))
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
            Directory.Move(nueva.Ruta, nueva.Destino);
        }
        catch
        {
            Directory.Move(borrando, nueva.Destino);
            throw;
        }
        try
        {
            Retirar(borrando, nueva.HuellaMarca);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // La demo ya tiene la carpeta nueva: lo que quede de la vieja lo limpia el siguiente resembrado.
        }
    }

    /// <summary>
    /// Borra una carpeta de la demo que no está en su sitio, después de comprobar otra vez que no es un enlace, que lleva la
    /// marca con <paramref name="huella"/> y que no tiene enlaces dentro. La marca, la última.
    /// </summary>
    private static void Retirar(string carpeta, string huella)
    {
        var raiz = new DirectoryInfo(carpeta);
        if (IdentidadArchivo.EsEnlace(raiz)) throw new InvalidOperationException(MensajeEnlace);
        ExigirMarca(carpeta, huella);
        ExigirSinEnlaces(carpeta);
        foreach (var entrada in raiz.EnumerateFileSystemInfos("*", Todo(recursivo: false)).ToList())
        {
            if (entrada is DirectoryInfo subcarpeta) subcarpeta.Delete(recursive: true);
            else if (!entrada.Name.Equals(Marca, StringComparison.Ordinal)) entrada.Delete();
        }
        File.Delete(Path.Combine(carpeta, Marca));
        raiz.Delete();
    }

    /// <summary>Las carpetas nuevas o viejas que dejó un resembrado cortado, si son de esta demo. Las demás no se tocan.</summary>
    private static void LimpiarRestos(string destino, string huella)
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
                Retirar(resto, huella);
            }
            catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                // No es de esta demo o sigue abierta: se queda.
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
    /// (<see cref="FileMode.CreateNew"/>, <see cref="File.Copy(string, string)"/> sin sobrescribir). Si no se publica, al
    /// desecharla se borra.
    /// </summary>
    public sealed class CarpetaNueva : IDisposable
    {
        private readonly string _datosEjemplo;
        private bool _publicada;

        internal CarpetaNueva(string datosEjemplo, string ruta, string destino, string huellaMarca)
        {
            _datosEjemplo = datosEjemplo;
            Ruta = ruta;
            Destino = destino;
            HuellaMarca = huellaMarca;
        }

        /// <summary>Dónde se está construyendo.</summary>
        public string Ruta { get; }

        internal string Destino { get; }
        internal string HuellaMarca { get; }

        /// <summary>Copia un archivo de <c>datos-ejemplo</c> (ruta relativa) a la carpeta nueva, sin pisar nada.</summary>
        public void CopiarDeEjemplo(string rutaEjemplo, string rutaDestino)
        {
            var archivo = Path.Combine(Ruta, rutaDestino);
            Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
            File.Copy(Path.Combine(_datosEjemplo, rutaEjemplo), archivo);
        }

        /// <summary>Escribe un archivo nuevo en la carpeta nueva (ruta relativa), sin pisar nada.</summary>
        public void Escribir(string rutaDestino, string texto)
        {
            var archivo = Path.Combine(Ruta, rutaDestino);
            Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
            using var escritor = new StreamWriter(new FileStream(archivo, FileMode.CreateNew, FileAccess.Write));
            escritor.Write(texto);
        }

        /// <summary>Comprueba que no tiene enlaces y la cambia por la Curriculum de ahora.</summary>
        /// <exception cref="InvalidOperationException">Hay un enlace o la de ahora ya no es de la demo.</exception>
        public void Publicar()
        {
            PreparadorCarpetaDemo.Publicar(this);
            _publicada = true;
        }

        /// <summary>Si no se ha publicado, la borra (con las mismas comprobaciones que la vieja).</summary>
        public void Dispose()
        {
            if (_publicada || !Directory.Exists(Ruta)) return;
            try
            {
                Retirar(Ruta, HuellaMarca);
            }
            catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                // La limpia el siguiente resembrado (LimpiarRestos).
            }
        }
    }
}
