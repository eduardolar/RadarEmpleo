using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>La plantilla fija del correo (<see cref="PlantillaCorreo.Proponer"/>).</summary>
public class PlantillaCorreoTests
{
    [Fact]
    public void Proponer_ConCartaYNombre_TextoExacto()
    {
        var correo = PlantillaCorreo.Proponer("Desarrollador .NET", "Inditec Sistemas", "Ana Pérez", conCarta: true);

        Assert.Equal(new CorreoPropuesto("Candidatura: Desarrollador .NET – Ana Pérez",
            "Hola:\n\nOs escribo para presentar mi candidatura al puesto de Desarrollador .NET en Inditec Sistemas. " +
            "Adjunto mi CV y mi carta de presentación.\n\nQuedo a vuestra disposición.\n\nUn saludo,\nAna Pérez"), correo);
    }

    [Fact]
    public void Proponer_SinCartaNiNombre_SoloElCvYSinFirma()
    {
        var correo = PlantillaCorreo.Proponer("Backend", "Inditec", "  ", conCarta: false);

        Assert.Equal(new CorreoPropuesto("Candidatura: Backend",
            "Hola:\n\nOs escribo para presentar mi candidatura al puesto de Backend en Inditec. " +
            "Adjunto mi CV.\n\nQuedo a vuestra disposición.\n\nUn saludo."), correo);
        Assert.Equal(correo, PlantillaCorreo.Proponer("Backend", "Inditec", null, conCarta: false));
    }

    [Fact]
    public void Proponer_PasaLoDeLaCandidaturaAUnaLinea_YSiempreCumpleLaValidacion()
    {
        var correo = PlantillaCorreo.Proponer("Dev\r\nBcc: x@y.example\u202E\u200B", " Inditec\t\u0007S.A. ", "Ana\u2028Pérez", conCarta: false);

        Assert.Equal("Candidatura: Dev Bcc: x@y.example – Ana Pérez", correo.Asunto);
        Assert.Contains("al puesto de Dev Bcc: x@y.example en Inditec S.A. Adjunto", correo.Cuerpo);
        Assert.EndsWith("Un saludo,\nAna Pérez", correo.Cuerpo);
        Assert.Equal(correo.Asunto, ValidacionCorreo.Asunto(correo.Asunto));
        Assert.Equal(correo.Cuerpo, ValidacionCorreo.Cuerpo(correo.Cuerpo));
    }

    [Fact]
    public void Proponer_ConUnPuestoMuyLargo_RecortaElPuestoYNoElNombre()
    {
        var correo = PlantillaCorreo.Proponer(new string('x', 200), "Inditec", "Ana Pérez", conCarta: false);

        Assert.Equal("Candidatura: " + new string('x', 125) + " – Ana Pérez", correo.Asunto);
        Assert.Equal(150, correo.Asunto.Length);
        Assert.Contains("al puesto de " + new string('x', 200) + " en Inditec.", correo.Cuerpo);
        Assert.Equal(correo.Asunto, ValidacionCorreo.Asunto(correo.Asunto));

        var sinNombre = PlantillaCorreo.Proponer(new string('x', 200), "Inditec", null, conCarta: false);
        Assert.Equal("Candidatura: " + new string('x', 137), sinNombre.Asunto);
    }

    [Fact]
    public void Proponer_ConUnNombreMuyLargo_LoRecortaA60EnElAsunto_YEnLaFirmaVaEntero()
    {
        var correo = PlantillaCorreo.Proponer("Dev", "Inditec", new string('n', 100), conCarta: false);

        Assert.Equal("Candidatura: Dev – " + new string('n', 60), correo.Asunto);
        Assert.EndsWith("Un saludo,\n" + new string('n', 100), correo.Cuerpo);
    }

    [Fact]
    public void Proponer_NoParteLosEmojisCompuestos_YQuitaLosSustitutosSueltos()
    {
        const char Zwj = (char)0x200D;
        var familia = char.ConvertFromUtf32(0x1F468) + Zwj + char.ConvertFromUtf32(0x1F469) + Zwj + char.ConvertFromUtf32(0x1F467);
        // El emoji queda justo en el corte: o entra entero o no entra.
        var puesto = new string('x', 120) + familia + "yy";

        var correo = PlantillaCorreo.Proponer(puesto, "Inditec" + (char)0xD800, "Ana" + familia + (char)0xDC00, conCarta: false);

        Assert.Equal("Candidatura: " + new string('x', 120) + " – Ana" + familia, correo.Asunto);
        Assert.Contains("al puesto de " + puesto + " en Inditec.", correo.Cuerpo);
        Assert.EndsWith("Un saludo,\nAna" + familia, correo.Cuerpo);
        Assert.Equal(correo.Asunto, ValidacionCorreo.Asunto(correo.Asunto));
        Assert.Equal(correo.Cuerpo, ValidacionCorreo.Cuerpo(correo.Cuerpo));
    }

    [Theory]
    [InlineData(" ", "Inditec")]
    [InlineData("Dev", "\u200B\n")]
    public void Proponer_SinPuestoOEmpresa_EsUnFalloDeCodigo(string puesto, string empresa)
    {
        Assert.Throws<ArgumentException>(() => PlantillaCorreo.Proponer(puesto, empresa, "Ana", conCarta: false));
    }
}
