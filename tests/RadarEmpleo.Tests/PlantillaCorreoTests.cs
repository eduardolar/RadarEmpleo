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
        var correo = PlantillaCorreo.Proponer("Dev\r\nBcc: x@y.es\u202E\u200B", " Inditec\t\u0007S.A. ", "Ana\u2028Pérez", conCarta: false);

        Assert.Equal("Candidatura: Dev Bcc: x@y.es – Ana Pérez", correo.Asunto);
        Assert.Contains("al puesto de Dev Bcc: x@y.es en Inditec S.A. Adjunto", correo.Cuerpo);
        Assert.EndsWith("Un saludo,\nAna Pérez", correo.Cuerpo);
        Assert.Equal(correo.Asunto, ValidacionCorreo.Asunto(correo.Asunto));
        Assert.Equal(correo.Cuerpo, ValidacionCorreo.Cuerpo(correo.Cuerpo));
    }

    [Fact]
    public void Proponer_ConUnPuestoMuyLargo_RecortaElAsuntoA150()
    {
        var correo = PlantillaCorreo.Proponer(new string('x', 200), "Inditec", "Ana", conCarta: false);

        Assert.Equal("Candidatura: " + new string('x', 137), correo.Asunto);
        Assert.Equal(correo.Asunto, ValidacionCorreo.Asunto(correo.Asunto));
    }

    [Theory]
    [InlineData(" ", "Inditec")]
    [InlineData("Dev", "\u200B\n")]
    public void Proponer_SinPuestoOEmpresa_EsUnFalloDeCodigo(string puesto, string empresa)
    {
        Assert.Throws<ArgumentException>(() => PlantillaCorreo.Proponer(puesto, empresa, "Ana", conCarta: false));
    }
}
