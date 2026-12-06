using System.Text.RegularExpressions;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>
/// Los largos de LinkedIn que repite el front (<c>LIMITES_LINKEDIN</c> y <c>LIMITES_MENSAJE_RECLUTADOR</c>, F16) son los mismos
/// que los de C# (<see cref="LimitesLinkedIn"/> y <see cref="LimitesMensajeReclutador"/>): si uno cambia, el otro también.
/// </summary>
public partial class LimitesLinkedInFrontTests
{
    private static string CarpetaContratos => Path.Combine(AppContext.BaseDirectory, "web-contratos");

    [Fact]
    public void LimitesDelPerfil_SonLosDeCSharp()
    {
        Assert.Equal(
            new Dictionary<string, int>
            {
                ["titular"] = LimitesLinkedIn.LargoTitular,
                ["acercaDe"] = LimitesLinkedIn.LargoAcercaDe,
                ["aptitudes"] = LimitesLinkedIn.MaximoAptitudes,
                ["aptitud"] = LimitesLinkedIn.LargoAptitud,
                ["puestos"] = LimitesLinkedIn.MaximoPuestos,
                ["cargo"] = LimitesLinkedIn.LargoCargo,
                ["empresa"] = LimitesLinkedIn.LargoEmpresa,
                ["textoPuesto"] = LimitesLinkedIn.LargoTextoPuesto,
                ["totalPegado"] = LimitesLinkedIn.LargoTotalPegado
            },
            Constante(Path.Combine(CarpetaContratos, "linkedin.interface.ts"), "LIMITES_LINKEDIN"));
    }

    [Fact]
    public void LimitesDelMensaje_SonLosDeCSharp()
    {
        Assert.Equal(
            new Dictionary<string, int>
            {
                ["nota"] = LimitesMensajeReclutador.LargoNota,
                ["mensaje"] = LimitesMensajeReclutador.LargoMensaje,
                ["nombre"] = LimitesMensajeReclutador.LargoNombre,
                ["comentario"] = LimitesMensajeReclutador.LargoComentario
            },
            Constante(Path.Combine(CarpetaContratos, "mensajes-linkedin.interface.ts"), "LIMITES_MENSAJE_RECLUTADOR"));
    }

    /// <summary>Los pares «clave: número» de <c>export const NOMBRE = { … } as const;</c>.</summary>
    private static Dictionary<string, int> Constante(string archivo, string nombre)
    {
        var texto = File.ReadAllText(archivo);
        var inicio = texto.IndexOf($"export const {nombre} = {{", StringComparison.Ordinal);
        Assert.True(inicio >= 0, $"No está {nombre} en {Path.GetFileName(archivo)}.");
        var cuerpo = texto[inicio..texto.IndexOf("} as const;", inicio, StringComparison.Ordinal)];
        return Par().Matches(cuerpo).ToDictionary(m => m.Groups[1].Value, m => int.Parse(m.Groups[2].Value.Replace("_", ""), System.Globalization.CultureInfo.InvariantCulture));
    }

    [GeneratedRegex(@"^\s*([a-zA-Z]+):\s*([0-9_]+),?\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Par();
}
