using System.Buffers;
using System.Globalization;
using System.Text;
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

    // Los mismos que Invisibles() salvo ZWJ (U+200D) y los selectores de variante U+FE00-FE0F y U+E0100-E01EF: de esos
    // decide NoPermitidosSalvoEmoji() según dónde están. Los «tag» siguen fuera.
    [GeneratedRegex(@"[\p{Cc}\p{Cf}\p{Co}\u034F\u115F\u1160\u3164\uFFA0-[\t\n\r\u200D]]|\uDB40[\uDC00-\uDC7F]",
        RegexOptions.CultureInvariant)]
    private static partial Regex InvisiblesSalvoEmoji();

    /// <summary>
    /// Como <see cref="QuitarInvisibles"/>, pero deja el ZWJ y el selector de variante que forman parte de un emoji (no
    /// parte los emojis compuestos). Quita lo mismo que cuenta <see cref="PrimerInvisibleSalvoEmoji"/>.
    /// </summary>
    public static string QuitarInvisiblesSalvoEmoji(string texto)
    {
        var fuera = NoPermitidosSalvoEmoji(texto);
        var limpio = new StringBuilder(texto.Length);
        for (var i = 0; i < texto.Length; i++)
            if (!fuera[i]) limpio.Append(texto[i]);
        return limpio.ToString();
    }

    /// <summary>
    /// Como <see cref="PrimerInvisible"/>, pero deja pasar lo que forma un emoji: un ZWJ entre dos emojis y un solo
    /// selector de variante de texto o de emoji (U+FE0E, U+FE0F) detrás de un símbolo. Cuentan los demás selectores
    /// (U+FE00-FE0D, U+E0100-E01EF), los ZWJ y selectores sueltos o seguidos (con ellos se podrían esconder datos, uno por
    /// carácter) y las mitades sueltas de los pares de sustitutos UTF-16. Devuelve el primero (su primera unidad UTF-16).
    /// </summary>
    public static char? PrimerInvisibleSalvoEmoji(string texto)
    {
        var fuera = NoPermitidosSalvoEmoji(texto);
        var i = Array.IndexOf(fuera, true);
        return i < 0 ? null : texto[i];
    }

    private const int Zwj = 0x200D, SelectorTexto = 0xFE0E, SelectorEmoji = 0xFE0F;

    /// <summary>Las unidades UTF-16 que no se dejan pasar (las de <see cref="PrimerInvisibleSalvoEmoji"/>).</summary>
    private static bool[] NoPermitidosSalvoEmoji(string texto)
    {
        var fuera = new bool[texto.Length];
        foreach (Match hallado in InvisiblesSalvoEmoji().Matches(texto))
            Array.Fill(fuera, true, hallado.Index, hallado.Length);

        // Las runas con su posición; una mitad suelta de un par de sustitutos queda como U+FFFD y fuera.
        var runas = new List<(int Inicio, int Largo, Rune Runa)>();
        for (var i = 0; i < texto.Length;)
        {
            if (Rune.DecodeFromUtf16(texto.AsSpan(i), out var runa, out var largo) != OperationStatus.Done)
                fuera[i] = true;
            runas.Add((i, largo, runa));
            i += largo;
        }

        for (var k = 0; k < runas.Count; k++)
        {
            var valor = runas[k].Runa.Value;
            bool Simbolo(int j) => j >= 0 && j < runas.Count && EsSimbolo(runas[j].Runa);
            var vale = valor switch
            {
                SelectorTexto or SelectorEmoji => Simbolo(k - 1),
                Zwj => Simbolo(k + 1) && (Simbolo(k - 1)
                    || (k >= 1 && runas[k - 1].Runa.Value is SelectorTexto or SelectorEmoji && Simbolo(k - 2))),
                (>= 0xFE00 and <= 0xFE0D) or (>= 0xE0100 and <= 0xE01EF) => false,
                _ => true
            };
            if (!vale) Array.Fill(fuera, true, runas[k].Inicio, runas[k].Largo);
        }
        return fuera;
    }

    /// <summary>Un símbolo que no es ASCII (los emojis, los tonos de piel, ❤, ©…): lo que puede llevar selector o ZWJ.</summary>
    private static bool EsSimbolo(Rune runa) => runa.Value > 0x7F && runa != Rune.ReplacementChar && Rune.GetUnicodeCategory(runa) is
        UnicodeCategory.MathSymbol or UnicodeCategory.CurrencySymbol or UnicodeCategory.ModifierSymbol or UnicodeCategory.OtherSymbol;
}
