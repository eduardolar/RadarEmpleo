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

    // Los mismos que Invisibles() salvo los que unen o eligen la forma de un emoji: ZWJ (U+200D), los selectores de
    // variante U+FE00-FE0F y los suplementarios U+E0100-E01EF. Los «tag» siguen fuera.
    [GeneratedRegex(@"[\p{Cc}\p{Cf}\p{Co}\u034F\u115F\u1160\u3164\uFFA0-[\t\n\r\u200D]]|\uDB40[\uDC00-\uDC7F]",
        RegexOptions.CultureInvariant)]
    private static partial Regex InvisiblesSalvoEmoji();

    /// <summary>
    /// Como <see cref="QuitarInvisibles"/>, pero deja ZWJ y los selectores de variante (no parte los emojis compuestos), y
    /// quita también las mitades sueltas de los pares de sustitutos UTF-16.
    /// </summary>
    public static string QuitarInvisiblesSalvoEmoji(string texto)
    {
        var limpio = InvisiblesSalvoEmoji().Replace(texto, "");
        var sinSueltos = new System.Text.StringBuilder(limpio.Length);
        for (var i = 0; i < limpio.Length; i++)
        {
            if (EsPar(limpio, i)) sinSueltos.Append(limpio, i++, 2);
            else if (!char.IsSurrogate(limpio[i])) sinSueltos.Append(limpio[i]);
        }
        return sinSueltos.ToString();
    }

    /// <summary>
    /// Como <see cref="PrimerInvisible"/>, pero sin contar ZWJ ni los selectores de variante; una mitad suelta de un par
    /// de sustitutos UTF-16 (texto mal formado) sí cuenta.
    /// </summary>
    public static char? PrimerInvisibleSalvoEmoji(string texto)
    {
        for (var i = 0; i < texto.Length; i++)
        {
            if (EsPar(texto, i)) i++;
            else if (char.IsSurrogate(texto[i])) return texto[i];
        }
        return InvisiblesSalvoEmoji().Match(texto) is { Success: true } hallado ? hallado.Value[0] : null;
    }

    private static bool EsPar(string texto, int i) =>
        char.IsHighSurrogate(texto[i]) && i + 1 < texto.Length && char.IsLowSurrogate(texto[i + 1]);
}
