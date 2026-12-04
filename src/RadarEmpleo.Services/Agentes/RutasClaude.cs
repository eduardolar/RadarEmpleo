namespace RadarEmpleo.Services.Agentes;

/// <summary>Dónde está <c>claude.exe</c>. Lo comparten la API y el evaluador del encaje.</summary>
public static class RutasClaude
{
    /// <summary>
    /// El que instala npm: <c>%APPDATA%\npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe</c> (sin pasar por
    /// <c>claude.cmd</c>).
    /// </summary>
    /// <exception cref="InvalidOperationException">No se sabe dónde está <c>%APPDATA%</c>.</exception>
    public static string PorDefecto() => PorDefecto(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    /// <summary>
    /// La de npm bajo <paramref name="carpetaAppData"/>. Nunca relativa: sin una carpeta completa, la ruta saldría de la
    /// carpeta de trabajo y podría lanzar otro <c>claude.exe</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="carpetaAppData"/> está vacía o no es una ruta completa.</exception>
    public static string PorDefecto(string? carpetaAppData)
    {
        if (string.IsNullOrWhiteSpace(carpetaAppData) || !Path.IsPathFullyQualified(carpetaAppData))
            throw new InvalidOperationException(
                "No se sabe dónde está la carpeta %APPDATA%, y sin ella no se encuentra claude.exe: configura su ruta completa (Agentes:RutaClaude o --ruta-claude).");
        return Path.Combine(carpetaAppData, "npm", "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe");
    }

    /// <summary>
    /// La ruta configurada, con las variables de entorno expandidas y completada desde la carpeta de trabajo (nunca se
    /// busca en el PATH); vacía, <see cref="PorDefecto()"/>.
    /// </summary>
    public static string Efectiva(string? configurada) =>
        string.IsNullOrWhiteSpace(configurada) ? PorDefecto() : Path.GetFullPath(Environment.ExpandEnvironmentVariables(configurada));
}
