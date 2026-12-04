using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Services;

/// <summary>
/// Dónde están los datos de verdad de Eduardo (su BD, su perfil, su temporal) y cómo saber, sin fiarse del texto de la
/// ruta, si otra ruta llega a ellos: con los enlaces resueltos y por identidad de archivo. Lo usan la API al arrancar
/// (agentes falsos, correo falso y demo), y la demo en cada resembrado. Va en Services para que los dos usen la misma
/// comprobación.
/// </summary>
public static class RutasProtegidas
{
    /// <summary>
    /// ¿Está <paramref name="ruta"/> bajo la carpeta temporal del sistema (<see cref="EstaBajoTemporal"/>) y lejos de la
    /// carpeta de datos de Eduardo (<see cref="EsLaDeVerdad"/>)? Es lo que se exige a todo lo falso (agentes y correo).
    /// </summary>
    public static bool EsTemporal(string ruta) =>
        EstaBajoTemporal(ruta, Path.GetTempPath()) && !CarpetasDatosPosibles().Any(carpeta => EsLaDeVerdad(ruta, carpeta));

    /// <summary>
    /// <c>…\AppData\Local\RadarEmpleo</c> resuelta por Windows (<see cref="Environment.GetFolderPath(Environment.SpecialFolder)"/>,
    /// que no lee las variables de entorno): <c>%TEMP%</c> sí se puede cambiar y no basta por sí solo.
    /// </summary>
    public static string CarpetaDatosPorDefecto() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "RadarEmpleo");

    /// <summary>
    /// Las carpetas que pueden ser la de datos de Eduardo: la de <see cref="CarpetaDatosPorDefecto"/> y, en Windows, la que
    /// sale del perfil registrado para el usuario actual (<c>HKLM\…\ProfileList\&lt;SID&gt;\ProfileImagePath</c>).
    /// <see cref="Environment.GetFolderPath(Environment.SpecialFolder)"/> expande <c>%USERPROFILE%</c> del proceso, que quien
    /// arranca la API puede cambiar; el registro no.
    /// </summary>
    public static IReadOnlyList<string> CarpetasDatosPosibles()
    {
        var carpetas = new List<string> { CarpetaDatosPorDefecto() };
        if (OperatingSystem.IsWindows() && PerfilRegistrado() is { Length: > 0 } perfil)
            carpetas.Add(Path.Combine(perfil, "AppData", "Local", "RadarEmpleo"));
        return carpetas;
    }

    /// <summary>
    /// Las carpetas que pueden ser el perfil del usuario: la de <see cref="Environment.SpecialFolder.UserProfile"/> y, en
    /// Windows, la del registro (<see cref="CarpetasDatosPosibles"/> explica por qué las dos).
    /// </summary>
    public static IReadOnlyList<string> PerfilesUsuario()
    {
        var perfiles = new List<string> { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify) };
        if (OperatingSystem.IsWindows() && PerfilRegistrado() is { Length: > 0 } perfil) perfiles.Add(perfil);
        return [.. perfiles.Where(perfil => perfil.Length > 0)];
    }

    /// <summary>
    /// La carpeta temporal del usuario según el perfil del registro (<c>…\AppData\Local\Temp</c>), o null fuera de Windows.
    /// No sale de <c>TMP</c> ni <c>TEMP</c>, que quien arranca la API puede apuntar a cualquier carpeta del perfil.
    /// </summary>
    public static string? TemporalDelPerfilRegistrado() =>
        OperatingSystem.IsWindows() && PerfilRegistrado() is { Length: > 0 } perfil ? Path.Combine(perfil, "AppData", "Local", "Temp") : null;

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? PerfilRegistrado()
    {
        try
        {
            var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
            if (sid is null) return null;
            using var clave = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                $@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\{sid}");
            // ProfileImagePath es REG_EXPAND_SZ con %SystemDrive%: se expande con la variable del sistema, no la del perfil.
            return clave?.GetValue("ProfileImagePath", null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) is string valor
                ? valor.Replace("%SystemDrive%", Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                : null;
        }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// ¿Puede ser la BD de Eduardo? Sí si está dentro de <paramref name="carpetaDatos"/> (<see cref="EstaDentro"/>, con los
    /// enlaces ya resueltos, también uno roto), si es el mismo archivo que la BD por defecto, o si tiene más de un enlace duro.
    /// </summary>
    public static bool EsLaDeVerdad(string rutaBaseDatos, string carpetaDatos)
    {
        var ruta = RutaReal(rutaBaseDatos);
        var carpeta = RutaReal(carpetaDatos);
        if (EstaDentro(ruta, carpeta)) return true;
        return IdentidadArchivo.Leer(ruta) is { } archivo
            && (archivo.Enlaces > 1 || (IdentidadArchivo.Leer(Path.Combine(carpeta, "radar.db")) is { } real && archivo.MismoQue(real)));
    }

    /// <summary>
    /// ¿Es <paramref name="ruta"/> la carpeta <paramref name="carpeta"/> o está dentro? Por el texto, con los enlaces de las dos
    /// resueltos (<see cref="RutaReal"/>), o por identidad de archivo (ella o cualquiera de sus padres es el mismo objeto del
    /// disco que la carpeta aunque se llegue por un nombre 8.3, una junction o un enlace).
    /// </summary>
    public static bool EstaDentro(string ruta, string carpeta)
    {
        var real = RutaReal(ruta);
        var contenedora = Path.TrimEndingDirectorySeparator(RutaReal(carpeta));
        if (real.Equals(contenedora, StringComparison.OrdinalIgnoreCase)
            || real.StartsWith(contenedora + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
        if (IdentidadArchivo.Leer(contenedora) is not { } identidad) return false;
        for (var actual = real; !string.IsNullOrEmpty(actual); actual = Path.GetDirectoryName(actual))
            if (IdentidadArchivo.Leer(actual) is { } otra && otra.MismoQue(identidad)) return true;
        return false;
    }

    /// <summary>
    /// La ruta completa con los enlaces simbólicos y las junctions resueltos, parte a parte (también los rotos, que se
    /// cambian por su destino aunque no exista). Si hay demasiados saltos, la ruta tal cual.
    /// </summary>
    public static string RutaReal(string ruta)
    {
        var actual = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ruta));
        for (var saltos = 0; saltos < 32; saltos++)
        {
            var raiz = Path.GetPathRoot(actual) ?? "";
            var resuelta = raiz;
            string? cambio = null;
            var partes = actual[raiz.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < partes.Length; i++)
            {
                resuelta = Path.Combine(resuelta, partes[i]);
                if (Destino(resuelta) is not { } destino) continue;
                cambio = Path.Combine([Path.GetFullPath(destino, Path.GetDirectoryName(resuelta) ?? raiz), .. partes[(i + 1)..]]);
                break;
            }
            if (cambio is null) return actual;
            actual = Path.TrimEndingDirectorySeparator(cambio);
        }
        return actual;
    }

    private static string? Destino(string ruta)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(ruta) ? new DirectoryInfo(ruta) : new FileInfo(ruta);
            return info.LinkTarget;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// ¿Está la BD de verdad dentro de la carpeta temporal? No basta con comparar texto: se rechazan las rutas con
    /// <c>\?\</c> o <c>\.\</c>, las de red (<c>\localhost\C$\…</c>), los flujos alternativos (<c>::$DATA</c>) y
    /// cualquier enlace o junction entre la carpeta temporal y el archivo, que podrían llevar a la BD real
    /// (<see cref="RutasTemporales.EstaBajo"/>).
    /// </summary>
    public static bool EstaBajoTemporal(string rutaBaseDatos, string carpetaTemporal) =>
        RutasTemporales.EstaBajo(rutaBaseDatos, carpetaTemporal);

    /// <summary>¿Puede ser la BD de Eduardo (<see cref="EsLaDeVerdad"/> con cualquiera de <see cref="CarpetasDatosPosibles"/>)?</summary>
    public static bool EsBaseDatosDeVerdad(string rutaBaseDatos) =>
        CarpetasDatosPosibles().Any(carpeta => EsLaDeVerdad(rutaBaseDatos, carpeta));

    /// <summary>
    /// ¿Está <paramref name="ruta"/> dentro de la carpeta Curriculum del Escritorio (de cualquiera de los perfiles) o de la
    /// carpeta de datos de Eduardo? Ahí nunca escribe la demo.
    /// </summary>
    public static bool EnCarpetaProhibida(string ruta) =>
        PerfilesUsuario().Select(perfil => Path.Combine(perfil, "Desktop"))
            .Append(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolderOption.DoNotVerify))
            .Where(escritorio => escritorio.Length > 0)
            .Select(escritorio => Path.Combine(escritorio, "Curriculum"))
            .Concat(CarpetasDatosPosibles())
            .Any(prohibida => EstaDentro(ruta, prohibida));

    /// <summary>
    /// ¿Está <paramref name="ruta"/> en la carpeta temporal del perfil registrado, sin enlaces por el camino? En Windows el
    /// temporal está dentro del perfil y es el único sitio del perfil en el que escribe la demo. Fuera de Windows, nunca.
    /// </summary>
    public static bool EnElTemporalDelPerfil(string ruta) =>
        TemporalDelPerfilRegistrado() is { } temporal && EstaBajoTemporal(ruta, temporal);

    /// <summary>¿Está <paramref name="ruta"/> dentro del perfil del usuario?</summary>
    public static bool EnElPerfil(string ruta) => PerfilesUsuario().Any(perfil => EstaDentro(ruta, perfil));

    /// <summary>
    /// ¿Es <paramref name="carpetaCurriculum"/> una Curriculum de la demo? Configurada; nunca en una carpeta prohibida
    /// (<see cref="EnCarpetaProhibida"/>); y en el temporal del perfil registrado (<see cref="EnElTemporalDelPerfil"/>) o
    /// dentro de la carpeta de la BD de la demo (no ella misma), fuera del perfil y sin enlaces entre las dos. Nunca vale la
    /// de <see cref="Path.GetTempPath"/>, que sale de <c>TMP</c> y <c>TEMP</c>. Se compara como <see cref="EsLaDeVerdad"/>:
    /// con los enlaces resueltos y por identidad de archivo.
    /// </summary>
    public static bool EsCurriculumDeLaDemo(string? carpetaCurriculum, string rutaBaseDatos)
    {
        if (string.IsNullOrWhiteSpace(carpetaCurriculum)) return false;
        var curriculum = Path.GetFullPath(Environment.ExpandEnvironmentVariables(carpetaCurriculum.Trim()));
        if (EnCarpetaProhibida(curriculum)) return false;
        if (EnElTemporalDelPerfil(curriculum)) return true;

        var carpetaBd = Path.GetDirectoryName(Path.GetFullPath(rutaBaseDatos))!;
        return EstaDentro(curriculum, carpetaBd) && !EstaDentro(carpetaBd, curriculum) && !EnElPerfil(curriculum)
            && RutasTemporales.EstaBajo(curriculum, carpetaBd);
    }
}
