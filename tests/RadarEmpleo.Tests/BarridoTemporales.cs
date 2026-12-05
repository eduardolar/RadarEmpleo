using System.Runtime.CompilerServices;

namespace RadarEmpleo.Tests;

/// <summary>
/// Limpia lo que dejaron otras ejecuciones de los tests en la carpeta temporal: si un archivo seguía abierto al
/// terminar (Windows no deja borrarlo), se queda ahí. Al cargar el ensamblado se borra lo que empiece por
/// <c>radar-tests-</c> o <c>radar-cola-</c> y tenga más de un día; nada más (en %TEMP% hay worktrees y artefactos de
/// otros) ni nada reciente (puede ser de otra ejecución en marcha).
/// </summary>
internal static class BarridoTemporales
{
    /// <summary>Los prefijos de lo que crean los tests en la carpeta temporal.</summary>
    public static readonly string[] Prefijos = ["radar-tests-", "radar-cola-"];

    /// <summary>Lo más reciente que se deja: ninguna ejecución de los tests dura tanto.</summary>
    public static readonly TimeSpan Antiguedad = TimeSpan.FromHours(24);

    // Los tests son un ejecutable (xUnit v3) y nadie más carga su ensamblado: aquí el inicializador de módulo es justo
    // lo que se quiere.
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void AlCargar() => Barrer(Path.GetTempPath(), DateTime.UtcNow - Antiguedad);

    /// <summary>
    /// Borra de <paramref name="carpeta"/> (sin entrar en las demás subcarpetas) los archivos y carpetas de los tests
    /// modificados por última vez antes de <paramref name="limiteUtc"/>. Lo que no se pueda borrar se deja, sin fallar.
    /// </summary>
    /// <returns>Cuántos se han borrado.</returns>
    public static int Barrer(string carpeta, DateTime limiteUtc)
    {
        IEnumerable<FileSystemInfo> entradas;
        try
        {
            entradas = new DirectoryInfo(carpeta).EnumerateFileSystemInfos()
                .Where(e => Prefijos.Any(p => e.Name.StartsWith(p, StringComparison.Ordinal)))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }

        var borrados = 0;
        foreach (var entrada in entradas)
        {
            try
            {
                if (entrada.LastWriteTimeUtc >= limiteUtc) continue;
                if (entrada is DirectoryInfo subcarpeta) subcarpeta.Delete(recursive: true);
                else entrada.Delete();
                borrados++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Sigue abierto o sin permiso: ya caerá en otra ejecución.
            }
        }
        return borrados;
    }
}
