using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>Lo que admite la vista previa de un correo (<see cref="ValidacionCorreo"/>): destino, asunto y cuerpo.</summary>
public class ValidacionCorreoTests
{
    [Theory]
    [InlineData("nombre@empresa.es", "nombre@empresa.es")]
    [InlineData("  Nombre.Apellido@Empresa.COM ", "nombre.apellido@empresa.com")]
    [InlineData("rrhh+ofertas@sub.empresa-grande.co.uk", "rrhh+ofertas@sub.empresa-grande.co.uk")]
    [InlineData("o'neill_1@xn--espaa-rta.es", "o'neill_1@xn--espaa-rta.es")]
    public void Destino_Valido_SinEspaciosYEnMinusculas(string para, string esperado)
    {
        Assert.Equal(esperado, ValidacionCorreo.Destino(para, obligatoria: true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Destino_Vacio_EnElBorradorVale_YAlEnviarNo(string? para)
    {
        Assert.Equal("", ValidacionCorreo.Destino(para, obligatoria: false));

        var error = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Destino(para, obligatoria: true));
        Assert.Equal(("Escribe la dirección a la que se envía el correo.", "para"), (error.Message, error.Campo));
    }

    [Theory]
    [InlineData("a@b.es, c@d.es")]
    [InlineData("a@b.es;c@d.es")]
    [InlineData("a@b.es c@d.es")]
    [InlineData("Ana <ana@empresa.es>")]
    [InlineData("<ana@empresa.es>")]
    [InlineData("\"ana\"@empresa.es")]
    [InlineData("ana(rrhh)@empresa.es")]
    [InlineData("ana@[127.0.0.1]")]
    [InlineData("ana:x@empresa.es")]
    [InlineData("ana@empresa")]
    [InlineData("ana@empresa.e")]
    [InlineData("ana@empresa.123")]
    [InlineData("ana@-empresa.es")]
    [InlineData("ana@empresa-.es")]
    [InlineData("ana@empresa..es")]
    [InlineData(".ana@empresa.es")]
    [InlineData("ana.@empresa.es")]
    [InlineData("an..a@empresa.es")]
    [InlineData("ana@@empresa.es")]
    [InlineData("anaempresa.es")]
    [InlineData("@empresa.es")]
    [InlineData("ana@empresa.es\r\nBcc: otro@x.es")]
    [InlineData("ana@empresa.es\nx")]
    [InlineData("an\ta@empresa.es")]
    [InlineData("ana\u0000@empresa.es")]
    [InlineData("ana\u200B@empresa.es")]
    [InlineData("ana\u202E@empresa.es")]
    [InlineData("ana@empresa\u2066.es")]
    [InlineData("añá@empresa.es")]
    [InlineData("ana@españa.es")]
    [InlineData("ana@еmpresa.es")]
    public void Destino_QueNoEsUnaSolaDireccionLimpia_DaElMismo400(string para)
    {
        var error = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Destino(para, obligatoria: false));

        Assert.Equal((ValidacionCorreo.MensajeDestinoNoValido, "para"), (error.Message, error.Campo));
    }

    [Fact]
    public void Destino_LargosLimite()
    {
        static string Direccion(int ultimaEtiqueta) =>
            new string('a', 64) + "@" + new string('b', 63) + "." + new string('c', 63) + "." + new string('d', ultimaEtiqueta) + ".es";
        var justo = Direccion(58);
        Assert.Equal(254, justo.Length);

        Assert.Equal(justo, ValidacionCorreo.Destino(justo, true));

        var largo = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Destino(Direccion(59), true));
        Assert.Equal(("La dirección no puede pasar de 254 caracteres.", "para"), (largo.Message, largo.Campo));

        var localLargo = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Destino(new string('a', 65) + "@empresa.es", true));
        Assert.Equal((ValidacionCorreo.MensajeDestinoNoValido, "para"), (localLargo.Message, localLargo.Campo));

        var etiquetaLarga = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Destino("a@" + new string('b', 64) + ".es", true));
        Assert.Equal((ValidacionCorreo.MensajeDestinoNoValido, "para"), (etiquetaLarga.Message, etiquetaLarga.Campo));
    }

    [Theory]
    [InlineData("Candidatura: Desarrollador .NET – Ana Pérez", "Candidatura: Desarrollador .NET – Ana Pérez")]
    [InlineData("  Hola 👋 «comillas»  ", "Hola 👋 «comillas»")]
    public void Asunto_Valido_SinEspaciosAlrededor(string asunto, string esperado)
    {
        Assert.Equal(esperado, ValidacionCorreo.Asunto(asunto));
    }

    [Fact]
    public void Asunto_De150Vale_YDe151No()
    {
        Assert.Equal(new string('x', 150), ValidacionCorreo.Asunto(new string('x', 150)));

        var error = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Asunto(new string('x', 151)));
        Assert.Equal(("El asunto no puede pasar de 150 caracteres.", "asunto"), (error.Message, error.Campo));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public void Asunto_Vacio_Da400(string? asunto)
    {
        var error = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Asunto(asunto));
        Assert.Equal(("Escribe el asunto del correo.", "asunto"), (error.Message, error.Campo));
    }

    [Theory]
    [InlineData("Hola\r\nBcc: otro@x.es")]
    [InlineData("Hola\nmundo")]
    [InlineData("Hola\rmundo")]
    [InlineData("Hola\tmundo")]
    [InlineData("Hola\u0085mundo")]
    [InlineData("Hola\u2028mundo")]
    [InlineData("Hola\u2029mundo")]
    [InlineData("Hola\u0007")]
    [InlineData("Hola\u200Bmundo")]
    [InlineData("Hola\u202Emundo")]
    [InlineData("Hola\u2067mundo")]
    [InlineData("Hola\uFEFF")]
    public void Asunto_ConSaltosControlesOInvisibles_Da400(string asunto)
    {
        var error = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Asunto(asunto));
        Assert.Equal(("El asunto tiene que ir en una sola línea y sin caracteres invisibles.", "asunto"), (error.Message, error.Campo));
    }

    [Fact]
    public void Cuerpo_NormalizaLosSaltos_YRespetaTabuladoresEmojisYEspacios()
    {
        Assert.Equal("  Hola:\n\n\tlínea 👨\u200D👩\u200D👧\nfin\n\nx ",
            ValidacionCorreo.Cuerpo("  Hola:\r\n\r\n\tlínea 👨\u200D👩\u200D👧\rfin\u2028\u2029x "));
    }

    [Fact]
    public void Cuerpo_De5000Vale_YDe5001No_ContandoLosSaltosYaNormalizados()
    {
        var justo = string.Concat(Enumerable.Repeat("x\r\n", 1250)) + new string('y', 2500); // 1250*2 + 2500 = 5000 tras normalizar
        Assert.Equal(5000, ValidacionCorreo.Cuerpo(justo).Length);

        var error = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Cuerpo(new string('x', 5001)));
        Assert.Equal(("El texto del correo no puede pasar de 5000 caracteres.", "cuerpo"), (error.Message, error.Campo));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \r\n\t ")]
    public void Cuerpo_Vacio_Da400(string? cuerpo)
    {
        var error = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Cuerpo(cuerpo));
        Assert.Equal(("Escribe el texto del correo.", "cuerpo"), (error.Message, error.Campo));
    }

    [Theory]
    [InlineData("Hola\u0000")]
    [InlineData("Hola\u0007mundo")]
    [InlineData("Hola\u001Bmundo")]
    [InlineData("Hola\u007Fmundo")]
    [InlineData("Hola\u202Emundo")]
    [InlineData("Hola\u200Fmundo")]
    [InlineData("Hola\u2066mundo")]
    [InlineData("Hola\u061Cmundo")]
    public void Cuerpo_ConControlesOMarcasDeDireccion_Da400(string cuerpo)
    {
        var error = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Cuerpo(cuerpo));
        Assert.Equal(("El texto del correo tiene caracteres de control o que cambian el sentido del texto.", "cuerpo"),
            (error.Message, error.Campo));
    }
}
