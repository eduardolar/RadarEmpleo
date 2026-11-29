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
}
