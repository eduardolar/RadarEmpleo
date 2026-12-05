using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary><see cref="ReglasMovil"/>: nombre del móvil, hash, forma del secreto, último uso y dirección remota.</summary>
public class ReglasMovilTests
{
    [Fact]
    public void NormalizarNombre_QuitaEspaciosEInvisibles()
    {
        Assert.Equal("Móvil de Ana", ReglasMovil.NormalizarNombre("  Móvil​ de Ana \n"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ​ ")]
    public void NormalizarNombre_Vacio_Da400ConElCampo(string? nombre)
    {
        var error = Assert.Throws<ValidacionException>(() => ReglasMovil.NormalizarNombre(nombre));

        Assert.Equal((ReglasMovil.MensajeNombreVacio, "nombre"), (error.Message, error.Campo));
    }

    [Fact]
    public void NormalizarNombre_De60Vale_YDe61No()
    {
        Assert.Equal(new string('a', 60), ReglasMovil.NormalizarNombre(new string('a', 60)));
        var error = Assert.Throws<ValidacionException>(() => ReglasMovil.NormalizarNombre(new string('a', 61)));
        Assert.Equal((ReglasMovil.MensajeNombreLargo, "nombre"), (error.Message, error.Campo));
    }

    [Fact]
    public void Hash_EsElSha256EnHexadecimalMinusculas()
    {
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", ReglasMovil.Hash("abc"));
    }

    [Theory]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123-_6", true)]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123-_", false)]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123-_67", false)]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123+/6", false)]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123-_ñ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void FormatoValido_Solo43CaracteresDeBase64Url(string? secreto, bool esperado)
    {
        Assert.Equal(esperado, ReglasMovil.FormatoValido(secreto));
    }

    [Fact]
    public void TocaApuntarUso_NuncaOUnMinutoDespues()
    {
        var antes = new DateTime(2026, 10, 27, 10, 0, 0, DateTimeKind.Utc);

        Assert.True(ReglasMovil.TocaApuntarUso(null, antes));
        Assert.False(ReglasMovil.TocaApuntarUso(antes, antes.AddSeconds(59)));
        Assert.True(ReglasMovil.TocaApuntarUso(antes, antes.AddMinutes(1)));
    }

    [Theory]
    [InlineData(" Radar-PC.tail0000.ts.net ", "radar-pc.tail0000.ts.net")]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("radar-pc", null)]
    [InlineData("https://radar-pc.tail0000.ts.net", null)]
    [InlineData("radar-pc.tail0000.ts.net:443", null)]
    [InlineData("radar-pc.tail0000.ts.net/vincular", null)]
    [InlineData("*.tail0000.ts.net", null)]
    [InlineData("100.64.0.1", null)]
    public void DireccionValida_SoloUnNombreDeMaquina(string? direccion, string? esperada)
    {
        Assert.Equal(esperada, ReglasMovil.DireccionValida(direccion));
    }
}
