using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

public class TextosTests
{
    [Fact]
    public void Recortar_NoParteUnEmojiNiUnaLetraConSuMarca()
    {
        Assert.Equal("ab", Textos.Recortar("ab😀cd", 3));
        Assert.Equal("ab😀", Textos.Recortar("ab😀cd", 4));
        Assert.Equal("ab", Textos.Recortar("ab🇪🇸cd", 5));
        Assert.Equal("ab🇪🇸", Textos.Recortar("ab🇪🇸cd", 6));
        Assert.Equal("a", Textos.Recortar("ae\u0301b", 2));
        Assert.Equal("abc", Textos.Recortar("abc", 3));
        Assert.Equal("", Textos.Recortar("😀", 1));
    }

    [Fact]
    public void SalvoEmoji_QuitaYCuentaLoMismo_YDejaLosEmojisCompuestosEnteros()
    {
        static string T(params int[] codigos) => string.Concat(codigos.Select(char.ConvertFromUtf32));
        var familia = T(0x1F468, 0x200D, 0x1F469, 0x200D, 0x1F467);
        var corazon = T(0x2764, 0xFE0F);
        var escondido = T(0x61, 0x200D, 0x200D, 0x62, 0xFE01, 0xFE0F, 0xE0105, 0x200B, 0x2764, 0xFE0F, 0xFE0F, 0x1F600, 0x200D);
        var conSuelto = "x" + (char)0xD800 + "y";

        Assert.Equal("ab" + corazon + T(0x1F600), Textos.QuitarInvisiblesSalvoEmoji(escondido));
        Assert.Equal("xy", Textos.QuitarInvisiblesSalvoEmoji(conSuelto));
        Assert.Equal(familia + " " + corazon, Textos.QuitarInvisiblesSalvoEmoji(familia + " " + corazon));

        Assert.Equal((char)0x200D, Textos.PrimerInvisibleSalvoEmoji(escondido));
        Assert.Equal((char)0xD800, Textos.PrimerInvisibleSalvoEmoji(conSuelto));
        Assert.Null(Textos.PrimerInvisibleSalvoEmoji(familia + " " + corazon));
        Assert.Null(Textos.PrimerInvisibleSalvoEmoji(Textos.QuitarInvisiblesSalvoEmoji(escondido)));
    }
}
