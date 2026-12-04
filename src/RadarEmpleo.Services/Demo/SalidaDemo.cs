using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Services.Demo;

/// <summary>
/// Dónde puede dejar la consola <c>tools/RadarEmpleo.Demo</c> la demo que genera: en una carpeta nueva o vacía, sin
/// enlaces por el camino, fuera de cualquier repositorio git (el de RadarEmpleo tiene <c>datos-ejemplo</c>), fuera de la
/// carpeta Curriculum del Escritorio y de la carpeta de datos de Eduardo, y, dentro del perfil, solo en su temporal.
/// </summary>
public static class SalidaDemo
{
    public const string MensajeArchivo = "La salida es un archivo: tiene que ser una carpeta nueva o vacía.";
    public const string MensajeEnlace = "La carpeta de salida, o una de las carpetas en las que está, es un enlace: ponla en una carpeta normal.";
    public const string MensajeNoVacia = "La carpeta de salida no está vacía.";
    public const string MensajeRepositorio = "La carpeta de salida está dentro de un repositorio git: ponla fuera (por ejemplo, en la carpeta temporal).";
    public const string MensajeProhibida = "La carpeta de salida no puede estar en la carpeta Curriculum ni en la de datos de RadarEmpleo.";
    public const string MensajePerfil = "La carpeta de salida no puede estar en tu perfil, salvo en su carpeta temporal.";

    /// <summary>Por qué no vale <paramref name="salida"/> (ruta completa), o null si vale.</summary>
    public static string? Error(string salida)
    {
        salida = Path.GetFullPath(salida);
        if (File.Exists(salida)) return MensajeArchivo;
        for (var carpeta = new DirectoryInfo(salida); carpeta is not null; carpeta = carpeta.Parent)
        {
            if (carpeta.Exists && IdentidadArchivo.EsEnlace(carpeta)) return MensajeEnlace;
        }
        if (Directory.Exists(salida) && Directory.EnumerateFileSystemEntries(salida).Any()) return MensajeNoVacia;
        for (var carpeta = new DirectoryInfo(RutasProtegidas.RutaReal(salida)); carpeta is not null; carpeta = carpeta.Parent)
        {
            if (Directory.Exists(Path.Combine(carpeta.FullName, ".git")) || File.Exists(Path.Combine(carpeta.FullName, ".git")))
                return MensajeRepositorio;
        }
        if (RutasProtegidas.EnCarpetaProhibida(salida)) return MensajeProhibida;
        return RutasProtegidas.EnElPerfil(salida) && !RutasProtegidas.EnElTemporalDelPerfil(salida) ? MensajePerfil : null;
    }
}
