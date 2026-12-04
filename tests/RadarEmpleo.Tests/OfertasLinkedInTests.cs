using RadarEmpleo.Domain;
using RadarEmpleo.Services.Ofertas;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="OfertasLinkedIn"/> con fichas para invitados inventadas (<c>Fixtures/LinkedIn</c>): solo la descripción (con el
/// título) va al prompt, y está cerrada si fuera de ella lo dice, en español o en inglés.
/// </summary>
public class OfertasLinkedInTests
{
    private const string Id = "4123456789";
    private const string Invitado = "https://www.linkedin.com/jobs-guest/jobs/api/jobPosting/" + Id;

    public const string TextoAbierta = "Desarrollador .NET sénior\n\nSobre el puesto\n\nBuscamos una persona para el equipo de pagos.\n\n"
        + "- 5 años con C# y .NET\n- SQL Server y EF Core\n\nHíbrido: 2 días en la oficina.";

    public static string Ficha(string nombre) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "LinkedIn", nombre));

    private static DescargaOferta Descarga(string html) => new(null, 200, new Uri(Invitado), html);

    [Fact]
    public void Leer_UnaFichaAbierta_DaElTituloYLaDescripcionSinElRestoDeLaPagina()
    {
        Assert.Equal(new FichaLinkedIn(TextoAbierta, false), OfertasLinkedIn.Leer(Ficha("abierta.html")));
    }

    [Theory]
    [InlineData("cerrada-en.html", "Senior .NET Developer\n\nJoin the payments team.")]
    [InlineData("cerrada-es.html", "Desarrollador .NET sénior\n\nBuscamos una persona para el equipo de pagos.")]
    public void Leer_UnaFichaQueYaNoAdmiteSolicitudes_EstaCerrada(string ficha, string texto)
    {
        Assert.Equal(new FichaLinkedIn(texto, true), OfertasLinkedIn.Leer(Ficha(ficha)));
    }

    [Fact]
    public void Leer_LaDescripcionHablaDeOfertasCerradas_NoLaCierra()
    {
        const string Html = """<div class="show-more-less-html__markup"><p>Si ves «No longer accepting applications», escríbenos.</p></div>""";

        Assert.Equal(new FichaLinkedIn("Si ves «No longer accepting applications», escríbenos.", false), OfertasLinkedIn.Leer(Html));
    }

    [Theory]
    [InlineData("""<div class="show-more-less-html__markup--clamp"><p>Texto</p></div>""")]
    [InlineData("""<div class="otra-show-more-less-html__markup"><p>Texto</p></div>""")]
    [InlineData("""<div class="show-more-less-html__markup">   <script>x()</script></div>""")]
    [InlineData("""<p>show-more-less-html__markup</p>""")]
    [InlineData("")]
    public void Leer_SinUnaDescripcionConTexto_DaNull(string html)
    {
        Assert.Null(OfertasLinkedIn.Leer(html));
    }

    [Fact]
    public void Leer_UnMuroDeInicioDeSesion_DaNull()
    {
        Assert.Null(OfertasLinkedIn.Leer(Ficha("login.html")));
    }

    [Fact]
    public void Leer_UnaFichaRecortadaSinCierre_LeeHastaElFinal()
    {
        const string Html = """<h2 class="top-card-layout__title">Analista</h2><div class="show-more-less-html__markup"><div><p>Requisitos: SQL.""";

        Assert.Equal(new FichaLinkedIn("Analista\n\nRequisitos: SQL.", false), OfertasLinkedIn.Leer(Html));
    }

    [Fact]
    public void Leer_MilesDeClasesSinEtiqueta_TerminaEnseguida()
    {
        var html = string.Concat(Enumerable.Repeat("show-more-less-html__markup ", 80_000));

        Assert.Null(OfertasLinkedIn.Leer(html));
    }

    [Fact]
    public void Decidir_UnaFichaAbierta_AbiertaConElTextoParaElPrompt()
    {
        var comprobada = OfertasLinkedIn.Decidir(Descarga(Ficha("abierta.html")), Id);

        Assert.Equal(new ComprobacionOferta(EstadoOferta.Abierta, OfertasLinkedIn.MotivoAbierta, true), comprobada!.Comprobacion);
        Assert.Equal(new DescargaOferta(null, 200, new Uri(Invitado), TextoAbierta), comprobada.Pagina);
    }

    [Fact]
    public void Decidir_UnaFichaCerrada_CerradaSinTextoParaElPrompt()
    {
        var comprobada = OfertasLinkedIn.Decidir(Descarga(Ficha("cerrada-es.html")), Id);

        Assert.Equal(new ComprobacionOferta(EstadoOferta.Cerrada, OfertasLinkedIn.MotivoCerrada), comprobada!.Comprobacion);
        Assert.Equal(new DescargaOferta(null, 200, new Uri(Invitado), "Desarrollador .NET sénior\n\nBuscamos una persona para el equipo de pagos."),
            comprobada.Pagina);
    }

    [Theory]
    [InlineData(404)]
    [InlineData(429)]
    public void Decidir_UnaRespuestaQueNoEs2xx_DaNull(int codigo)
    {
        Assert.Null(OfertasLinkedIn.Decidir(DescargaOferta.Fallida(FalloDescarga.CodigoNoValido, codigo, new Uri(Invitado)), Id));
    }

    [Fact]
    public void Decidir_UnMuroDeInicioDeSesion_DaNull()
    {
        Assert.Null(OfertasLinkedIn.Decidir(Descarga(Ficha("login.html")) with { UrlFinal = new Uri("https://www.linkedin.com/authwall") }, Id));
    }

    /// <summary>Solo vale la respuesta de la dirección pedida: ni la de otra oferta ni otra ruta, aunque traiga una descripción.</summary>
    [Theory]
    [InlineData("https://www.linkedin.com/jobs-guest/jobs/api/jobPosting/4123456780")]
    [InlineData("https://www.linkedin.com/jobs/view/4123456789")]
    [InlineData("https://www.linkedin.com/authwall?jobPosting/4123456789")]
    public void Decidir_UnaRespuestaDeOtraDireccion_DaNull(string urlFinal)
    {
        Assert.Null(OfertasLinkedIn.Decidir(Descarga(Ficha("abierta.html")) with { UrlFinal = new Uri(urlFinal) }, Id));
    }

    /// <summary>La frase solo cierra dentro del aviso de oferta cerrada: ni en el título, ni en la descripción, ni suelta.</summary>
    [Theory]
    [InlineData("""<h2 class="top-card-layout__title">Ya no se aceptan solicitudes</h2>""")]
    [InlineData("""<h2 class="top-card-layout__title"><span class="closed-job">No longer accepting applications</span></h2>""")]
    [InlineData("""<p>No longer accepting applications</p>""")]
    [InlineData("""<figure class="closed-job"><figcaption>Más de 100 solicitudes</figcaption></figure>""")]
    public void Leer_LaFraseFueraDelAvisoDeOfertaCerrada_NoLaCierra(string cabecera)
    {
        var html = cabecera + """<div class="show-more-less-html__markup"><p>SQL.</p><figure class="closed-job">Ya no se aceptan solicitudes</figure></div>""";

        Assert.False(OfertasLinkedIn.Leer(html)!.Cerrada);
    }

    [Theory]
    [InlineData("""<figure class="closed-job"><figcaption class="closed-job__flavor--closed">No longer accepting applications</figcaption></figure>""")]
    [InlineData("""<figcaption class="closed-job__flavor--closed">Ya no acepta solicitudes</figcaption>""")]
    [InlineData("""<figure class="closed-job"><span>YA NO SE ACEPTAN SOLICITUDES</span></figure>""")]
    public void Leer_ElAvisoDeOfertaCerradaConLaFrase_LaCierra(string aviso)
    {
        Assert.True(OfertasLinkedIn.Leer(aviso + """<div class="show-more-less-html__markup"><p>SQL.</p></div>""")!.Cerrada);
    }

    [Fact]
    public void Leer_MilesDeAvisosSinCierreDentroDeLaDescripcion_TerminaEnseguida()
    {
        var html = """<div class="show-more-less-html__markup"><p>SQL.</p>""" + string.Concat(Enumerable.Repeat("""<i class="closed-job">""", 60_000));

        Assert.False(OfertasLinkedIn.Leer(html)!.Cerrada);
    }
}
