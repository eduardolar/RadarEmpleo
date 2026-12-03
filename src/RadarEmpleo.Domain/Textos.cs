using System.Globalization;
using System.Text.RegularExpressions;

namespace RadarEmpleo.Domain;

/// <summary>Utilidades de texto que no dependen de nada: las usan los prompts de los agentes y los servicios.</summary>
public static partial class Textos
{
    /// <summary>
    /// Los primeros <paramref name="largo"/> caracteres como mucho, sin partir un emoji (un par de sustitutos, una bandera,
    /// un tono de piel) ni una letra con sus marcas: corta donde empieza un elemento de texto.
    /// </summary>
    public static string Recortar(string texto, int largo)
    {
        if (texto.Length <= largo) return texto;
        var corte = 0;
        foreach (var inicio in StringInfo.ParseCombiningCharacters(texto))
        {
            if (inicio > largo) break;
            corte = inicio;
        }
        return texto[..corte];
    }

    // Controles (salvo tabulador y saltos), formato, uso privado, rellenos de Hangul, CGJ, selectores de variante y los
    // «tag» U+E0000-E007F y los selectores de variante suplementarios U+E0100-E01EF (en UTF-16, U+DB40 seguido de
    // U+DC00-DC7F y de U+DD00-DDEF).
    [GeneratedRegex(@"[\p{Cc}\p{Cf}\p{Co}\u034F\u115F\u1160\u3164\uFFA0\uFE00-\uFE0F-[\t\n\r]]|\uDB40[\uDC00-\uDC7F\uDD00-\uDDEF]",
        RegexOptions.CultureInvariant)]
    private static partial Regex Invisibles();

    /// <summary>
    /// Quita los controles (salvo tabulador y saltos), los de formato (ancho cero, marcas de dirección del texto, guion
    /// blando, BOM), los de uso privado y los «tag»: lo que serviría para esconder texto que Claude lee y Eduardo no ve.
    /// </summary>
    public static string QuitarInvisibles(string texto) => Invisibles().Replace(texto, "");

    /// <summary>El primer carácter que no se ve (su primera unidad UTF-16), o null si no hay ninguno.</summary>
    public static char? PrimerInvisible(string texto) =>
        Invisibles().Match(texto) is { Success: true } hallado ? hallado.Value[0] : null;
}
