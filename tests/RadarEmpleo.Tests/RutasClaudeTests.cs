using RadarEmpleo.Services.Agentes;

namespace RadarEmpleo.Tests;

/// <summary>La ruta de <c>claude.exe</c> que usan la API y el evaluador del encaje (<see cref="RutasClaude"/>).</summary>
public class RutasClaudeTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Efectiva_SinConfigurar_DaLaDeNpm(string? configurada)
    {
        var ruta = RutasClaude.Efectiva(configurada);

        Assert.Equal(RutasClaude.PorDefecto(), ruta);
        Assert.True(Path.IsPathFullyQualified(ruta));
        Assert.EndsWith(Path.Combine("npm", "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe"), ruta);
    }

    [Fact]
    public void Efectiva_ConUnNombreRelativo_DaUnaRutaCompletaDesdeLaCarpetaDeTrabajoYNoBuscaEnElPath()
    {
        var ruta = RutasClaude.Efectiva("claude.exe");

        Assert.True(Path.IsPathFullyQualified(ruta));
        Assert.Equal(Path.Combine(Environment.CurrentDirectory, "claude.exe"), ruta);
    }

    [Fact]
    public void Efectiva_ExpandeLasVariablesDeEntorno()
    {
        // Una variable propia del test: %TEMP% no existe en Linux (el CI).
        const string variable = "RADAR_TEST_RUTA";
        var antes = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, Path.GetTempPath());

            var ruta = RutasClaude.Efectiva(Path.Combine($"%{variable}%", "claude.exe"));

            Assert.Equal(Path.GetFullPath(Path.Combine(Path.GetTempPath(), "claude.exe")), ruta);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, antes);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("AppData\\Roaming")] // relativa: saldría de la carpeta de trabajo
    public void PorDefecto_SinUnaCarpetaAppDataCompleta_LanzaUnErrorClaro(string? carpeta)
    {
        var error = Assert.Throws<InvalidOperationException>(() => RutasClaude.PorDefecto(carpeta));

        Assert.Contains("%APPDATA%", error.Message);
        Assert.Contains("ruta completa", error.Message);
    }

    [Fact]
    public void PorDefecto_ConLaCarpetaAppData_DaLaDeNpmDentro()
    {
        var carpeta = Path.Combine(Path.GetTempPath(), "radar-appdata");

        Assert.Equal(Path.Combine(carpeta, "npm", "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe"),
            RutasClaude.PorDefecto(carpeta));
    }
}
