using System.Text.RegularExpressions;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Cómo se busca en su fuente una cita que da Claude (Revisar, ResponderFormulario y las tareas que se apoyan en citas):
/// letra a letra, tras dejar los dos textos como se enseñan en el prompt (en una línea, sin invisibles, en NFKC salvo «º»,
/// «ª» y «…», como <see cref="PlantillaPrompt.Nfkc"/>) y con cada tramo de espacios como uno solo.
/// </summary>
public static partial class Citas
{
    /// <summary>El texto como se compara una cita (véase <see cref="Citas"/>), sin espacios a los lados.</summary>
    public static string Comparable(string texto) => SinEspaciosDeMas(texto).Trim();

    /// <summary>¿Está <paramref name="cita"/> en <paramref name="fuente"/>, comparadas con <see cref="Comparable"/>? Una cita vacía, no.</summary>
    public static bool Esta(string? cita, string? fuente)
    {
        if (cita is null || fuente is null) return false;
        var comparable = Comparable(cita);
        return comparable.Length > 0 && Comparable(fuente).Contains(comparable, StringComparison.Ordinal);
    }

    /// <summary>Como <see cref="Comparable"/>, pero sin quitar los espacios de los lados: hacen falta para pegar los tramos de un párrafo.</summary>
    internal static string SinEspaciosDeMas(string texto) =>
        Espacios().Replace(PlantillaPrompt.Nfkc(PlantillaPrompt.QuitarInvisibles(PlantillaPrompt.EnUnaLinea(texto))), " ");

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Espacios();
}
