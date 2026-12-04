using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Ofertas;
using RadarEmpleo.Services.Pdf;

namespace RadarEmpleo.Api.Configuracion;

/// <summary>Monta lo que los agentes necesitan de la configuración y comprueba que tiene sentido al arrancar.</summary>
public static class ConfiguracionAgentes
{
    /// <summary>Las opciones del ejecutor a partir de las de la API (Services no referencia a Api).</summary>
    public static OpcionesEjecutor Opciones(OpcionesAgentes agentes, OpcionesRadar radar)
    {
        var carpetaDatos = string.IsNullOrWhiteSpace(agentes.CarpetaDatos)
            ? Path.GetDirectoryName(radar.RutaBaseDatosEfectiva())!
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(agentes.CarpetaDatos));
        ExigirModeloValido(agentes);
        return new OpcionesEjecutor(agentes.RutaClaudeEfectiva(), agentes.ArgumentosPrevios, carpetaDatos,
            agentes.TopeGastoDiarioUsd, agentes.VersionProbada)
        {
            RutaExclusion = radar.RutaBaseDatosEfectiva(),
            TopePreparacionUsd = agentes.TopePreparacionUsd,
            ModeloExtraerRegistro = SinEspaciosONull(agentes.ModeloExtraerRegistro),
            ModeloRastreo = SinEspaciosONull(agentes.ModeloRastreo),
            ModeloRedactar = SinEspaciosONull(agentes.ModeloRedactar),
            ModeloRevisar = SinEspaciosONull(agentes.ModeloRevisar),
            ModeloMejorarPerfil = SinEspaciosONull(agentes.ModeloMejorarPerfil),
            EditarPerfil = radar.EditarPerfil
        };
    }

    private static string? SinEspaciosONull(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();

    /// <summary>
    /// <c>Agentes:ModeloExtraerRegistro</c>, <c>Agentes:ModeloRastreo</c>, <c>Agentes:ModeloRedactar</c>, <c>Agentes:ModeloRevisar</c> y <c>Agentes:ModeloMejorarPerfil</c>, cada uno vacío (el de la definición) o un nombre
    /// de modelo (<see cref="ConstructorArgumentos.EsModeloValido"/>, la misma regla con la que se montan los argumentos).
    /// </summary>
    /// <exception cref="InvalidOperationException">Alguno no es un nombre de modelo válido.</exception>
    public static void ExigirModeloValido(OpcionesAgentes agentes)
    {
        ExigirModeloValido(agentes.ModeloExtraerRegistro, nameof(OpcionesAgentes.ModeloExtraerRegistro));
        ExigirModeloValido(agentes.ModeloRastreo, nameof(OpcionesAgentes.ModeloRastreo));
        ExigirModeloValido(agentes.ModeloRedactar, nameof(OpcionesAgentes.ModeloRedactar));
        ExigirModeloValido(agentes.ModeloRevisar, nameof(OpcionesAgentes.ModeloRevisar));
        ExigirModeloValido(agentes.ModeloMejorarPerfil, nameof(OpcionesAgentes.ModeloMejorarPerfil));
    }

    private static void ExigirModeloValido(string? modelo, string clave)
    {
        if (string.IsNullOrWhiteSpace(modelo)) return;
        if (!ConstructorArgumentos.EsModeloValido(modelo.Trim()))
            throw new InvalidOperationException(
                $"Agentes:{clave} no es un nombre de modelo válido («sonnet», «haiku», «claude-haiku-4-5»…); déjalo vacío para usar el de por defecto.");
    }

    /// <summary>
    /// El ejecutor configurado. El falso solo se admite en modo Local y con una base de datos que no sea la de por
    /// defecto: nunca debe dejar ejecuciones inventadas en la BD de Eduardo.
    /// </summary>
    /// <exception cref="InvalidOperationException">Ejecutor falso con la BD por defecto o en modo Demo.</exception>
    public static IEjecutorClaude Ejecutor(IServiceProvider servicios, OpcionesAgentes agentes, OpcionesRadar radar)
    {
        if (agentes.Ejecutor != TipoEjecutor.Falso)
            return ActivatorUtilities.CreateInstance<EjecutorClaudeCli>(servicios);

        ExigirFalsoPermitido(agentes, radar);
        var falso = new EjecutorClaudeFalso(servicios.GetRequiredService<IClock>());
        falso.CargarDe(CarpetaRespuestasFalso(agentes));
        return falso;
    }

    /// <summary>
    /// El descargador de ofertas: con el ejecutor falso, también el falso (decisión 9 de la F7b: la demo y las pruebas no
    /// salen a internet), con <c>descargas.json</c> de la misma carpeta que las respuestas del ejecutor.
    /// </summary>
    public static IDescargadorOfertas Descargador(OpcionesAgentes agentes) =>
        agentes.Ejecutor == TipoEjecutor.Falso
            ? new DescargadorOfertasFalso().CargarDe(CarpetaRespuestasFalso(agentes))
            : new DescargadorOfertasHttp(new ConectorSeguro(new ResolvedorDnsSistema()));

    /// <summary>
    /// El conversor de .docx a PDF: con el ejecutor falso, también el falso (ni la demo ni los tests abren Word); si no,
    /// Word oculto (<see cref="ConversorPdfWord"/>), que no lanza nada hasta que se le pide una conversión.
    /// </summary>
    public static IConversorPdf ConversorPdf(IServiceProvider servicios, OpcionesAgentes agentes) =>
        agentes.Ejecutor == TipoEjecutor.Falso
            ? new ConversorPdfFalso()
            : ActivatorUtilities.CreateInstance<ConversorPdfWord>(servicios, OpcionesConversorPdf.PorDefecto());

    private static string CarpetaRespuestasFalso(OpcionesAgentes agentes) =>
        string.IsNullOrWhiteSpace(agentes.CarpetaRespuestasFalso)
            ? Path.Combine(AppContext.BaseDirectory, "datos-ejemplo", "agentes")
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(agentes.CarpetaRespuestasFalso));

    /// <summary>
    /// Comprueba la configuración de los agentes al arrancar, antes de abrir la BD: el falso, solo en modo Local y con la
    /// BD bajo la carpeta temporal del sistema (<see cref="EstaBajoTemporal"/>); <c>ArgumentosPrevios</c>, solo con el
    /// falso (es para los tests: con el Cli dejaría meter argumentos delante de los de la tarea).
    /// </summary>
    /// <exception cref="InvalidOperationException">La configuración no se admite.</exception>
    public static void ExigirFalsoPermitido(OpcionesAgentes agentes, OpcionesRadar radar)
    {
        if (agentes.Ejecutor != TipoEjecutor.Falso)
        {
            if (agentes.ArgumentosPrevios.Count > 0)
                throw new InvalidOperationException("Agentes:ArgumentosPrevios solo se admite en los tests, nunca con Agentes:Ejecutor=Cli.");
            return;
        }
        if (radar.Modo != ModoEjecucion.Local)
            throw new InvalidOperationException("Agentes:Ejecutor=Falso solo se admite en modo Local.");
        if (!EsTemporal(radar.RutaBaseDatosEfectiva()))
            throw new InvalidOperationException("Agentes:Ejecutor=Falso solo se admite con una base de datos temporal (bajo %TEMP%): usa --RadarEmpleo:RutaBaseDatos.");
    }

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
}
