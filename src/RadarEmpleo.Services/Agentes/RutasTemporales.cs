namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Saber si una ruta está de verdad dentro de la carpeta temporal del sistema. Lo usan la API al arrancar (el ejecutor
/// falso solo con una base de datos temporal) y <see cref="EjecutorClaudeFalso"/> antes de escribir el informe de ejemplo
/// de un rastreo: nunca en la carpeta Curriculum de Eduardo.
/// </summary>
public static class RutasTemporales
{
    /// <summary>
    /// ¿Está <paramref name="ruta"/> de verdad dentro de <paramref name="carpetaTemporal"/>? No basta con comparar texto: se
    /// rechazan las rutas con <c>\?\</c> o <c>\.\</c>, las de red (<c>\localhost\C$\…</c>), los flujos alternativos
    /// (<c>::$DATA</c>) y cualquier enlace o junction entre la carpeta temporal y el archivo, que podrían llevar fuera.
    /// </summary>
    public static bool EstaBajo(string ruta, string carpetaTemporal)
    {
        if (ruta.StartsWith(@"\\", StringComparison.Ordinal) || ruta.StartsWith("//", StringComparison.Ordinal)) return false;
        string completa, temporal;
        try
        {
            completa = Path.GetFullPath(ruta);
            temporal = Path.TrimEndingDirectorySeparator(Path.GetFullPath(carpetaTemporal));
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
        // Fuera de Windows las mayúsculas cuentan: «/TMP/x» no está bajo «/tmp».
        var comparacion = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (completa.IndexOf(':', 2) >= 0 || !completa.StartsWith(temporal + Path.DirectorySeparatorChar, comparacion))
            return false;

        // Ni la carpeta temporal ni nada entre ella y el archivo puede ser un enlace.
        for (var actual = completa; actual.Length >= temporal.Length; actual = Path.GetDirectoryName(actual) ?? "")
        {
            var info = new FileInfo(actual);
            if (info.Exists || Directory.Exists(actual))
            {
                var atributos = File.GetAttributes(actual);
                if ((atributos & FileAttributes.ReparsePoint) != 0) return false;
            }
            if (actual.Length == temporal.Length) break;
        }
        return true;
    }
}
