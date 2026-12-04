using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>Lo que admite la vista previa de un correo (<see cref="ValidacionCorreo"/>): destino, asunto y cuerpo.</summary>
public class ValidacionCorreoTests
{
    [Theory]
    [InlineData("nombre@empresa.example", "nombre@empresa.example")]
    [InlineData("  Nombre.Apellido@Empresa.EXAMPLE ", "nombre.apellido@empresa.example")]
    [InlineData("rrhh+ofertas@sub.empresa-grande.co.example", "rrhh+ofertas@sub.empresa-grande.co.example")]
    [InlineData("o'neill_1@xn--espaa-rta.example", "o'neill_1@xn--espaa-rta.example")]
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
    [InlineData("a@b.example, c@d.example")]
    [InlineData("a@b.example;c@d.example")]
    [InlineData("a@b.example c@d.example")]
    [InlineData("Ana <ana@empresa.example>")]
    [InlineData("<ana@empresa.example>")]
    [InlineData("\"ana\"@empresa.es")]
    [InlineData("ana(rrhh)@empresa.es")]
    [InlineData("ana@[127.0.0.1]")]
    [InlineData("ana:x@empresa.example")]
    [InlineData("ana@empresa")]
    [InlineData("ana@empresa.e")]
    [InlineData("ana@empresa.123")]
    [InlineData("ana@-empresa.example")]
    [InlineData("ana@empresa-.example")]
    [InlineData("ana@empresa..es")]
    [InlineData(".ana@empresa.example")]
    [InlineData("ana.@empresa.example")]
    [InlineData("an..a@empresa.example")]
    [InlineData("ana@@empresa.es")]
    [InlineData("anaempresa.es")]
    [InlineData("@empresa.es")]
    [InlineData("ana@empresa.example\r\nBcc: otro@x.example")]
    [InlineData("ana@empresa.example\nx")]
    [InlineData("an\ta@empresa.example")]
    [InlineData("ana\u0000@empresa.example")]
    [InlineData("ana\u200B@empresa.example")]
    [InlineData("ana\u202E@empresa.example")]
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
    [InlineData("Hola\r\nBcc: otro@x.example")]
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
        Assert.Equal(("El texto del correo tiene caracteres de control o invisibles.", "cuerpo"), (error.Message, error.Campo));
    }

    /// <summary>Invisibles (ancho cero, BOM, guion blando, uso privado) y mitades sueltas de sustitutos UTF-16.</summary>
    [Theory]
    [InlineData(0x200B)]
    [InlineData(0xFEFF)]
    [InlineData(0x00AD)]
    [InlineData(0xE000)]
    [InlineData(0x2060)]
    [InlineData(0xD800)]
    [InlineData(0xDC00)]
    public void Cuerpo_YAsunto_ConInvisiblesOSustitutosSueltos_Da400(int codigo)
    {
        var texto = "Hola" + (char)codigo + "mundo";

        var cuerpo = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Cuerpo(texto));
        Assert.Equal((ValidacionCorreo.MensajeCuerpoNoValido, "cuerpo"), (cuerpo.Message, cuerpo.Campo));
        var asunto = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Asunto(texto));
        Assert.Equal((ValidacionCorreo.MensajeAsuntoNoValido, "asunto"), (asunto.Message, asunto.Campo));
    }

    [Fact]
    public void Cuerpo_YAsunto_AdmitenEmojisCompuestos_PeroNoSustitutosSueltosNiAlReves()
    {
        const char Zwj = (char)0x200D, Variante = (char)0xFE0F;
        var familia = char.ConvertFromUtf32(0x1F468) + Zwj + char.ConvertFromUtf32(0x1F469) + Zwj + char.ConvertFromUtf32(0x1F467);
        var texto = "Hola " + familia + " " + (char)0x2764 + Variante;

        Assert.Equal(texto, ValidacionCorreo.Asunto(texto));
        Assert.Equal(texto, ValidacionCorreo.Cuerpo(texto));

        foreach (var malo in new[] { "Hola" + (char)0xD83D, "Hola" + (char)0xDE00 + (char)0xD83D })
        {
            Assert.Equal(ValidacionCorreo.MensajeAsuntoNoValido, Assert.Throws<ValidacionException>(() => ValidacionCorreo.Asunto(malo)).Message);
            Assert.Equal(ValidacionCorreo.MensajeCuerpoNoValido, Assert.Throws<ValidacionException>(() => ValidacionCorreo.Cuerpo(malo)).Message);
        }
    }

    private static string Texto(int[] codigos) => string.Concat(codigos.Select(char.ConvertFromUtf32));

    /// <summary>Uniones y selectores fuera de un emoji: con ellos se podrían esconder datos, uno por carácter.</summary>
    [Theory]
    [InlineData(0x61, 0x200D, 0x62)]                          // ZWJ entre letras
    [InlineData(0x48, 0x6F, 0x200D, 0x200D, 0x6C, 0x61)]      // dos ZWJ seguidos
    [InlineData(0x1F600, 0x200D)]                             // ZWJ al final
    [InlineData(0x200D, 0x1F600)]                             // ZWJ al principio
    [InlineData(0x1F600, 0x200D, 0x61)]                       // ZWJ entre un emoji y una letra
    [InlineData(0x2B, 0x200D, 0x2B)]                          // ZWJ entre símbolos ASCII
    [InlineData(0x61, 0xFE0F)]                                // selector detrás de una letra
    [InlineData(0x31, 0xFE0F)]                                // selector detrás de una cifra
    [InlineData(0xFE0F, 0x61)]                                // selector al principio
    [InlineData(0x2764, 0xFE0F, 0xFE0F)]                      // dos selectores seguidos
    [InlineData(0x2764, 0xFE0E, 0xFE0F)]                      // de texto y de emoji seguidos
    [InlineData(0x2764, 0xFE01)]                              // selector U+FE00-FE0D
    [InlineData(0x48, 0x6F, 0x6C, 0x61, 0xE0100)]             // selector suplementario
    [InlineData(0x1F600, 0xE01EF)]                            // selector suplementario tras un emoji
    [InlineData(0x1F3F4, 0xE0067, 0xE007F)]                   // «tag»
    public void Cuerpo_YAsunto_ConUnionesOSelectoresFueraDeUnEmoji_Da400(params int[] codigos)
    {
        var texto = Texto(codigos);

        var asunto = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Asunto(texto));
        Assert.Equal((ValidacionCorreo.MensajeAsuntoNoValido, "asunto"), (asunto.Message, asunto.Campo));
        var cuerpo = Assert.Throws<ValidacionException>(() => ValidacionCorreo.Cuerpo(texto));
        Assert.Equal((ValidacionCorreo.MensajeCuerpoNoValido, "cuerpo"), (cuerpo.Message, cuerpo.Campo));
    }

    /// <summary>Los emojis compuestos de verdad siguen pasando enteros.</summary>
    [Theory]
    [InlineData(0x1F468, 0x200D, 0x1F469, 0x200D, 0x1F467)]           // familia
    [InlineData(0x2764, 0xFE0F)]                                       // corazón rojo
    [InlineData(0x2764, 0xFE0E)]                                       // corazón de texto
    [InlineData(0x1F469, 0x1F3FD, 0x200D, 0x1F4BB)]                    // tecnóloga con tono de piel
    [InlineData(0x1F468, 0x200D, 0x2764, 0xFE0F, 0x200D, 0x1F468)]     // pareja (ZWJ tras el selector)
    [InlineData(0x1F3F3, 0xFE0F, 0x200D, 0x1F308)]                     // bandera arcoíris
    [InlineData(0x00A9, 0xFE0F, 0x20, 0x61)]                           // © con selector
    public void Cuerpo_YAsunto_AdmitenEmojisCompuestosDeVerdad(params int[] codigos)
    {
        var texto = "Hola " + Texto(codigos) + " fin";

        Assert.Equal(texto, ValidacionCorreo.Asunto(texto));
        Assert.Equal(texto, ValidacionCorreo.Cuerpo(texto));
    }
}
