using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>Nombres de los CV y cartas que prepara la app (<see cref="NombresCandidatura"/>).</summary>
public class NombresCandidaturaTests
{
    private const string Persona = "Ejemplo_Persona";

    [Theory]
    [InlineData("Marco Talento", "MarcoTalento")]
    [InlineData("Telefónica Tech, S.A.U.", "TelefonicaTech")]
    [InlineData("Ingeniería Ñandú Sociedad Limitada", "IngenieriaNandu")]
    [InlineData("NovaIT", "NovaIT")]
    [InlineData("acme software s.l.", "AcmeSoftware")]
    [InlineData("Ernst & Young", "ErnstYoung")]
    [InlineData("..\\..\\Fuera/secreto", "FueraSecreto")]
    [InlineData("Café: «Ñu»?*|<>, S.L.", "CafeNu")]
    [InlineData("Café: «Ñu» <S.L.>", "CafeNuSL")]
    [InlineData("S.L.", "SL")]
    [InlineData("Consultoría de Transformación Digital Internacional", "ConsultoriaDeTransformacionDig")]
    [InlineData("¿¡!?", NombresCandidatura.EmpresaSinNombre)]
    [InlineData("", NombresCandidatura.EmpresaSinNombre)]
    [InlineData(null, NombresCandidatura.EmpresaSinNombre)]
    public void Empresa_QuitaTildesSimbolosYFormaJuridicaEnPascalCase(string? nombre, string esperado)
    {
        Assert.Equal(esperado, NombresCandidatura.Empresa(nombre));
    }

    [Fact]
    public void Empresa_NombreLargo_SeCortaEnTreintaCaracteres()
    {
        var empresa = NombresCandidatura.Empresa("Consultoría de Transformación Digital Internacional");

        Assert.Equal(NombresCandidatura.LargoEmpresa, empresa.Length);
        Assert.Matches("^[A-Za-z0-9]+$", empresa);
    }

    [Theory]
    [InlineData("CV_Ejemplo_Persona_NET_Acme.docx", "Carta_Presentacion_Ejemplo_Persona_Acme.docx")]
    [InlineData("CV_Ejemplo_Persona_NET_Acme_2.docx", "Carta_Presentacion_Ejemplo_Persona_Acme_2.docx")]
    [InlineData("cv_ejemplo_persona_net_acme.DOCX", "Carta_Presentacion_Ejemplo_Persona_Acme.docx")]
    [InlineData("CV_Ejemplo_Persona_NET.docx", "Carta_Presentacion_Ejemplo_Persona.docx")]
    [InlineData("CV_Ejemplo_Persona_Java_Acme.docx", "Carta_Presentacion_Ejemplo_Persona_Acme.docx")] // la carta no lleva el stack
    [InlineData("CV_Ejemplo_Persona_NET_Otra.docx", null)]
    [InlineData("Ejemplo_Persona_NET_Acme.docx", null)]
    [InlineData("CV_Ejemplo_Persona_NET_Acme.pdf", null)]
    public void CartaDe_LaDeLaMismaPersonaYEmpresa_QuitandoElStack(string cv, string? esperada)
    {
        string[] carpeta =
        [
            "CV_Ejemplo_Persona_NET_Acme.docx", "Carta_Presentacion_Ejemplo_Persona_Acme.docx",
            "Carta_Presentacion_Ejemplo_Persona_Acme.pdf", "Carta_Presentacion_Ejemplo_Persona_Acme_2.docx",
            "Carta_Presentacion_Ejemplo_Persona.docx", "Carta_Presentacion_Otra_Persona_Acme.docx", "Notas_Acme.docx"
        ];

        Assert.Equal(esperada, NombresCandidatura.CartaDe(cv, carpeta));
    }

    [Theory]
    [InlineData("CV_Persona_Inventada_Tecnico_Programador_Acme.docx", "Carta_Presentacion_Persona_Inventada_Acme.docx")]
    [InlineData("CV_Persona_Inventada_Java_Angular_Acme.docx", "Carta_Presentacion_Persona_Inventada_Acme.docx")]
    [InlineData("CV_Persona_Inventada_Java_Angular_Spring_Acme.docx", "Carta_Presentacion_Persona_Inventada_Acme.docx")]
    [InlineData("CV_Persona_Inventada_Java_Angular_Acme_2.docx", "Carta_Presentacion_Persona_Inventada_Acme_2.docx")]
    [InlineData("CV_Persona_Inventada_Java_Angular_BetaSoft.docx", "Carta_Presentacion_Persona_Inventada_BetaSoft.docx")]
    [InlineData("CV_Persona_Inventada_NET_BetaSoft.docx", "Carta_Presentacion_Persona_Inventada_BetaSoft.docx")]
    // Sin empresa, un stack de varias palabras al final no se quita: podría ser «Java» y la empresa «Angular».
    [InlineData("CV_Persona_Inventada_Java_Angular.docx", null)]
    [InlineData("CV_Persona_Inventada_Java_Angular_Otra.docx", null)]
    public void CartaDe_ConStackDeVariasPalabras(string cv, string? esperada)
    {
        string[] carpeta =
        [
            cv, "Carta_Presentacion_Persona_Inventada_Acme.docx", "Carta_Presentacion_Persona_Inventada_Acme_2.docx",
            "Carta_Presentacion_Persona_Inventada_BetaSoft.docx", "Carta_Presentacion_Persona_Inventada.docx",
            "Carta_Presentacion_Persona_Acme.docx", "Carta_Presentacion_Persona_BetaSoft.docx"
        ];

        Assert.Equal(esperada, NombresCandidatura.CartaDe(cv, carpeta));
    }

    [Fact]
    public void CartaDe_GanaLaQueQuitaMenosPalabras()
    {
        // «Persona_Acme» también sale quitando «Inventada_Java», pero «Persona_Inventada_Acme» solo quita el stack.
        Assert.Equal("Carta_Presentacion_Persona_Inventada_Acme.docx", NombresCandidatura.CartaDe("CV_Persona_Inventada_Java_Acme.docx",
            ["Carta_Presentacion_Persona_Acme.docx", "Carta_Presentacion_Persona_Inventada_Acme.docx"]));
    }

    [Fact]
    public void CartaDe_ConDosQueValen_NoElige()
    {
        // Quitando «Persona» o quitando «NET» sale una carta distinta: no se sabe cuál es.
        Assert.Null(NombresCandidatura.CartaDe("CV_Ejemplo_Persona_NET.docx",
            ["Carta_Presentacion_Ejemplo_Persona.docx", "Carta_Presentacion_Ejemplo_NET.docx"]));
    }

    [Fact]
    public void Previstos_SinStack_ElCvVaSinStackNiRelleno()
    {
        var juego = NombresCandidatura.Previstos(Persona, null, "Acme Software", conCarta: true, ["CV_Ejemplo_Persona_AcmeSoftware.docx"]);

        Assert.Equal(new JuegoNombres("CV_Ejemplo_Persona_AcmeSoftware_2", "Carta_Presentacion_Ejemplo_Persona_AcmeSoftware_2"), juego);
    }

    [Fact]
    public void Previstos_ConStack_ComoElegir()
    {
        Assert.Equal(NombresCandidatura.Elegir(Persona, "NET", "Acme Software", true, []),
            NombresCandidatura.Previstos(Persona, "NET", "Acme Software", true, []));
        Assert.Equal(NombresCandidatura.CampoStack,
            Assert.Throws<ValidacionException>(() => NombresCandidatura.Previstos(Persona, "C#", "Acme", true, [])).Campo);
    }

    [Fact]
    public void Elegir_SinStack_NoVale()
    {
        Assert.Throws<ValidacionException>(() => NombresCandidatura.Elegir(Persona, null, "Acme", true, []));
    }

    [Fact]
    public void Elegir_CarpetaVacia_NombresSinSufijo()
    {
        var juego = NombresCandidatura.Elegir(Persona, "NET", "Telefónica Tech", conCarta: true, []);

        Assert.Equal(new JuegoNombres("CV_Ejemplo_Persona_NET_TelefonicaTech", "Carta_Presentacion_Ejemplo_Persona_TelefonicaTech"), juego);
        Assert.Equal(
            ["CV_Ejemplo_Persona_NET_TelefonicaTech.docx", "CV_Ejemplo_Persona_NET_TelefonicaTech.pdf",
             "Carta_Presentacion_Ejemplo_Persona_TelefonicaTech.docx", "Carta_Presentacion_Ejemplo_Persona_TelefonicaTech.pdf"],
            juego.Archivos());
    }

    [Fact]
    public void Elegir_SinCarta_SoloElCv()
    {
        var juego = NombresCandidatura.Elegir(Persona, "Java", "Acme", conCarta: false, []);

        Assert.Equal(new JuegoNombres("CV_Ejemplo_Persona_Java_Acme", null), juego);
        Assert.Throws<ArgumentException>(() => juego.Base(TipoDocumento.Carta));
    }

    [Theory]
    [InlineData("CV_Ejemplo_Persona_NET_Acme.pdf")]
    [InlineData("cv_ejemplo_persona_net_acme.DOCX")]
    [InlineData("Carta_Presentacion_Ejemplo_Persona_Acme.docx")]
    public void Elegir_UnoDelJuegoYaExiste_TodoElJuegoLlevaElSufijoDos(string existente)
    {
        var juego = NombresCandidatura.Elegir(Persona, "NET", "Acme", conCarta: true, [existente, "otro.pdf"]);

        Assert.Equal(new JuegoNombres("CV_Ejemplo_Persona_NET_Acme_2", "Carta_Presentacion_Ejemplo_Persona_Acme_2"), juego);
    }

    [Fact]
    public void Elegir_ElDosTambienExiste_PasaAlTres()
    {
        var juego = NombresCandidatura.Elegir(Persona, "NET", "Acme", conCarta: false,
            ["CV_Ejemplo_Persona_NET_Acme.docx", "CV_Ejemplo_Persona_NET_Acme_2.pdf"]);

        Assert.Equal(new JuegoNombres("CV_Ejemplo_Persona_NET_Acme_3", null), juego);
    }

    [Fact]
    public void Elegir_SinCartaYConLaCartaOcupada_NoNecesitaSufijo()
    {
        var juego = NombresCandidatura.Elegir(Persona, "NET", "Acme", conCarta: false, ["Carta_Presentacion_Ejemplo_Persona_Acme.pdf"]);

        Assert.Equal("CV_Ejemplo_Persona_NET_Acme", juego.Cv);
    }

    [Fact]
    public void Elegir_TodosLosSufijosOcupados_ReglaNegocio()
    {
        var ocupados = Enumerable.Range(1, NombresCandidatura.SufijoMaximo)
            .Select(n => n == 1 ? "CV_Ejemplo_Persona_NET_Acme.pdf" : $"CV_Ejemplo_Persona_NET_Acme_{n}.pdf");

        var ex = Assert.Throws<ReglaNegocioException>(() => NombresCandidatura.Elegir(Persona, "NET", "Acme", false, ocupados));

        Assert.Equal("Ya hay 99 versiones de esta candidatura en la carpeta de la semana. Aparta alguna y vuelve a intentarlo.", ex.Message);
    }

    [Theory]
    [InlineData("NET")]
    [InlineData("Java17")]
    [InlineData("A")]
    [InlineData("ABCDEFGHIJ0123456789")]
    public void Stack_Valido_TalCual(string stack)
    {
        Assert.Equal(stack, NombresCandidatura.Stack(stack));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(".NET")]
    [InlineData("C#")]
    [InlineData("Java Spring")]
    [InlineData("Árbol")]
    [InlineData("NET_Core")]
    [InlineData("..")]
    [InlineData("ABCDEFGHIJ0123456789X")]
    public void Stack_NoValido_ValidacionConElCampo(string? stack)
    {
        var ex = Assert.Throws<ValidacionException>(() => NombresCandidatura.Elegir(Persona, stack, "Acme", false, []));

        Assert.Equal("stack", ex.Campo);
        Assert.Equal("El stack solo puede llevar letras sin tildes y números, sin espacios ni símbolos, y como mucho 20 (por ejemplo, «NET»).", ex.Message);
    }

    [Theory]
    [InlineData("Ejemplo_Persona", "Ejemplo_Persona")]
    [InlineData("  Ejemplo_Persona ", "Ejemplo_Persona")]
    [InlineData("Persona1", "Persona1")]
    public void Persona_Valida_Recortada(string configurada, string esperada)
    {
        Assert.Equal(esperada, NombresCandidatura.Persona(configurada));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ejemplo Persona")]
    [InlineData("_Ejemplo")]
    [InlineData("Ejemplo__Persona")]
    [InlineData("Ejemplo_")]
    [InlineData("Peña_Ejemplo")]
    [InlineData("..\\Ejemplo")]
    public void Persona_FaltaONoValida_ReglaNegocio(string? configurada)
    {
        var ex = Assert.Throws<ReglaNegocioException>(() => NombresCandidatura.Elegir(configurada, "NET", "Acme", false, []));

        Assert.Equal(NombresCandidatura.MensajeSinPersona, ex.Message);
    }

    [Fact]
    public void Persona_MasDeSesentaCaracteres_ReglaNegocio()
    {
        Assert.Throws<ReglaNegocioException>(() => NombresCandidatura.Persona(new string('a', NombresCandidatura.LargoPersona + 1)));
        Assert.Equal(new string('a', 60), NombresCandidatura.Persona(new string('a', 60)));
    }

    [Theory]
    [InlineData(TipoDocumento.GuiaEntrevista)]
    [InlineData(TipoDocumento.Correo)]
    [InlineData(TipoDocumento.Otro)]
    public void Base_TipoQueNoEsCvNiCarta_Excepcion(TipoDocumento tipo)
    {
        var juego = new JuegoNombres("CV_x", "Carta_x");

        Assert.Throws<ArgumentException>(() => juego.Base(tipo));
    }

    // ---- La empresa del nombre de un CV --------------------------------------------------------------------------

    [Theory]
    [InlineData("CV_Ejemplo_Persona_NET_TelefonicaTech.docx", "Telefonica Tech")]
    [InlineData("CV_Ejemplo_Persona_NET_TelefonicaTech_2.docx", "Telefonica Tech")]
    [InlineData("cv_ejemplo_persona_Java_ACMESoft_99.PDF", "ACME Soft")]
    [InlineData("CV_Ejemplo_Persona_NET_NovaIT.pdf", "Nova IT")]
    [InlineData("CV_Ejemplo_Persona_NET_Estudio54.docx", "Estudio54")]
    [InlineData("CV_Ejemplo_Persona_NET_54.docx", "54")] // una empresa solo con cifras, sin sufijo
    public void EmpresaDeCv_NombreDeLaApp_LaEmpresaEnPalabras(string nombre, string empresa)
    {
        Assert.Equal(empresa, NombresCandidatura.EmpresaDeCv(nombre, "Ejemplo_Persona"));
    }

    [Theory]
    [InlineData("CV_Ejemplo_Persona_NET.docx")] // el CV base, sin empresa
    [InlineData("CV_Ejemplo_Persona_NET_Acme_1.docx")] // «_1» no es un sufijo de la app
    [InlineData("CV_Ejemplo_Persona_NET_Acme_100.docx")]
    [InlineData("CV_Ejemplo_Persona_NET_Acme_02.docx")]
    [InlineData("CV_Ejemplo_Persona_NET_Acme_Otra_2.docx")]
    [InlineData("CV_Ejemplo_Persona_NET_.docx")]
    [InlineData("CV_Ejemplo_Persona_N.E.T_Acme.docx")]
    [InlineData("CV_Ejemplo_Persona_NET_Acme Ficticia.docx")]
    [InlineData("CV_Ejemplo_Persona_NET_Acme.txt")]
    [InlineData("CV_Otra_Persona_NET_Acme.docx")] // de otra persona
    [InlineData("Carta_Presentacion_Ejemplo_Persona_Acme.docx")]
    [InlineData("Mi CV (nuevo).docx")]
    [InlineData("")]
    public void EmpresaDeCv_NombreRaro_Null(string nombre)
    {
        Assert.Null(NombresCandidatura.EmpresaDeCv(nombre, "Ejemplo_Persona"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ejemplo__Persona")]
    public void EmpresaDeCv_SinPersonaValida_Null(string? persona)
    {
        Assert.Null(NombresCandidatura.EmpresaDeCv("CV_Ejemplo_Persona_NET_Acme.docx", persona));
    }
}
