using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Services.Demo;

/// <summary>Lo que necesitan el preparador y el sembrador de la demo. Va aparte de las opciones de la API (Services no la referencia).</summary>
/// <param name="EsDemo">Si la app va en modo Demo. Con false (Local) no se prepara ni se siembra nada, nunca.</param>
/// <param name="CarpetaCurriculum">La Curriculum de la demo, ya validada al arrancar (<c>ConfiguracionDemo.ExigirArranqueSeguro</c>).</param>
/// <param name="CarpetaDatosEjemplo">De dónde se copian los datos inventados: <see cref="DatosEjemploJuntoAlEjecutable"/>.</param>
public sealed record OpcionesDemo(bool EsDemo, string? CarpetaCurriculum, string CarpetaDatosEjemplo)
{
    /// <summary>La copia de <c>datos-ejemplo</c> que acompaña a la API y a la consola de la demo.</summary>
    public static string DatosEjemploJuntoAlEjecutable => Path.Combine(AppContext.BaseDirectory, "datos-ejemplo");
}

/// <summary>
/// Deja la Curriculum de la demo como una copia limpia de <c>datos-ejemplo</c>: el registro y el perfil con sus nombres de
/// verdad, los CV y los rastreos de ejemplo, y las carpetas de esta semana y de la anterior. Siempre copia (nunca enlaza) y
/// comprueba que nada de lo que hay es un enlace simbólico, una junction o un enlace duro: así en la demo el perfil, el
/// registro y los informes nunca se leen a través de un enlace (B1). La carpeta lleva la marca <see cref="Marca"/> (B2):
/// una carpeta con archivos y sin la marca no es de la demo, no se toca y la demo no arranca.
/// </summary>
public sealed class PreparadorCarpetaDemo(OpcionesDemo opciones)
{
    /// <summary>El archivo que dice que la carpeta es de la demo y que se puede borrar entera.</summary>
    public const string Marca = ".radar-demo";

    public const string MensajeSinMarca =
        "La carpeta Curriculum de la demo tiene archivos pero no es de la demo (le falta la marca .radar-demo): no se toca y la demo no arranca.";
    public const string MensajeEnlace =
        "En la carpeta de la demo o en datos-ejemplo hay un enlace (simbólico, junction o duro): la demo solo trabaja con copias y no arranca.";
    public const string MensajeSinCarpeta = "La demo necesita su carpeta Curriculum (RadarEmpleo:CarpetaCurriculum).";
    public const string MensajeLocal = "La demo solo se prepara y se siembra en modo Demo: en Local nunca se borra ni se rellena nada.";

    /// <summary>El CV inventado de <c>datos-ejemplo</c> del que salen los de las candidaturas de la demo.</summary>
    public const string CvDeEjemplo = "Candidaturas/Semana 2026-11-02 (2 - 8 nov)/CV_Ejemplo_Persona_NET_EmpresaEjemplo.pdf";

    private const string TextoMarca =
        "Carpeta de la demo de RadarEmpleo, con datos inventados. La demo la borra y la vuelve a crear cada hora.\n";

    /// <summary>La Curriculum de la demo, con la ruta completa.</summary>
    /// <exception cref="InvalidOperationException">No está configurada.</exception>
    public string Carpeta => string.IsNullOrWhiteSpace(opciones.CarpetaCurriculum)
        ? throw new InvalidOperationException(MensajeSinCarpeta)
        : Path.GetFullPath(Environment.ExpandEnvironmentVariables(opciones.CarpetaCurriculum.Trim()));

    /// <summary>
    /// Vacía la carpeta (solo si es de la demo) y la vuelve a llenar con la copia de <c>datos-ejemplo</c> para el día
    /// <paramref name="hoy"/> de Madrid. El registro queda con fecha <paramref name="ahoraUtc"/>, de la que sale el año de sus
    /// «DD/MM».
    /// </summary>
    /// <exception cref="InvalidOperationException">No es la demo, la carpeta no es de la demo o hay un enlace.</exception>
    public void Preparar(DateOnly hoy, DateTime ahoraUtc)
    {
        if (!opciones.EsDemo) throw new InvalidOperationException(MensajeLocal);
        var destino = Carpeta;
        var origen = Path.GetFullPath(opciones.CarpetaDatosEjemplo);
        ExigirSinEnlaces(origen);
        Vaciar(destino);

        // La marca va antes que nada: una copia cortada a medias sigue siendo de la demo.
        Directory.CreateDirectory(destino);
        File.WriteAllText(Path.Combine(destino, Marca), TextoMarca);
        var registro = Path.Combine(destino, RutasCurriculum.ArchivoRegistro);
        File.Copy(Path.Combine(origen, "registro-ejemplo.md"), registro);
        File.SetLastWriteTimeUtc(registro, ahoraUtc);
        File.Copy(Path.Combine(origen, "perfil-ejemplo.md"), Path.Combine(destino, RutasCurriculum.ArchivoPerfil));
        foreach (var carpeta in new[] { RutasCurriculum.CarpetaCandidaturas, RutasCurriculum.CarpetaInformesRastreo })
        {
            foreach (var archivo in Directory.GetFiles(Path.Combine(origen, carpeta), "*", SearchOption.AllDirectories))
                Copiar(archivo, Path.Combine(destino, carpeta, Path.GetRelativePath(Path.Combine(origen, carpeta), archivo)));
        }
        foreach (var dia in new[] { hoy, hoy.AddDays(-7) })
            Directory.CreateDirectory(Path.Combine(destino, RutasCurriculum.CarpetaCandidaturas, CarpetasSemana.Nombre(dia)));
        ExigirSinEnlaces(destino);
    }

    /// <summary>Copia un archivo de <c>datos-ejemplo</c> (ruta relativa con «/») a la carpeta de la demo.</summary>
    public void CopiarDeEjemplo(string rutaEjemplo, string rutaDestino) =>
        Copiar(Path.Combine(opciones.CarpetaDatosEjemplo, rutaEjemplo), Path.Combine(Carpeta, rutaDestino));

    /// <summary>Escribe un archivo nuevo en la carpeta de la demo (ruta relativa con «/»).</summary>
    public void Escribir(string rutaDestino, string texto)
    {
        var ruta = Path.Combine(Carpeta, rutaDestino);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllText(ruta, texto);
    }

    /// <summary>Comprueba que en la carpeta de la demo no hay ningún enlace (después de escribir en ella).</summary>
    /// <exception cref="InvalidOperationException">Hay alguno.</exception>
    public void ExigirSinEnlaces() => ExigirSinEnlaces(Carpeta);

    private static void Copiar(string origen, string destino)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
        File.Copy(origen, destino, overwrite: true);
    }

    /// <summary>
    /// Vacía la carpeta si es de la demo. Si no existe o está vacía, no hay nada que hacer; con archivos y sin la marca, no
    /// se toca. Antes de borrar se comprueba que no hay enlaces, así el borrado nunca sale de la carpeta.
    /// </summary>
    private static void Vaciar(string carpeta)
    {
        if (File.Exists(carpeta)) throw new InvalidOperationException(MensajeSinMarca);
        var raiz = new DirectoryInfo(carpeta);
        if (!raiz.Exists) return;
        if (IdentidadArchivo.EsEnlace(raiz)) throw new InvalidOperationException(MensajeEnlace);
        var dentro = raiz.EnumerateFileSystemInfos("*", Todo(recursivo: false)).ToList();
        if (dentro.Count == 0) return;
        if (!File.Exists(Path.Combine(carpeta, Marca))) throw new InvalidOperationException(MensajeSinMarca);
        ExigirSinEnlaces(carpeta);
        foreach (var entrada in dentro)
        {
            if (entrada is DirectoryInfo subcarpeta) subcarpeta.Delete(recursive: true);
            else entrada.Delete();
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
}
