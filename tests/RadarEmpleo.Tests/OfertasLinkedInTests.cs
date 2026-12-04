using RadarEmpleo.Domain;
using RadarEmpleo.Services.Ofertas;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="OfertasLinkedIn"/> con fichas para invitados inventadas (<c>Fixtures/LinkedIn</c>): solo la descripción (con el
/// título) va al prompt, y está cerrada si fuera de ella lo dice, en español o en inglés.
/// </summary>
public class OfertasLinkedInTests
{
    private const string Invitado = "https://www.linkedin.com/jobs-guest/jobs/api/jobPosting/4123456789";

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
        var comprobada = OfertasLinkedIn.Decidir(Descarga(Ficha("abierta.html")));

        Assert.Equal(new ComprobacionOferta(EstadoOferta.Abierta, OfertasLinkedIn.MotivoAbierta, true), comprobada!.Comprobacion);
        Assert.Equal(new DescargaOferta(null, 200, new Uri(Invitado), TextoAbierta), comprobada.Pagina);
    }

    [Fact]
    public void Decidir_UnaFichaCerrada_CerradaSinTextoParaElPrompt()
    {
        var comprobada = OfertasLinkedIn.Decidir(Descarga(Ficha("cerrada-es.html")));

        Assert.Equal(new ComprobacionOferta(EstadoOferta.Cerrada, OfertasLinkedIn.MotivoCerrada), comprobada!.Comprobacion);
    }

    [Theory]
    [InlineData(404)]
    [InlineData(429)]
    public void Decidir_UnaRespuestaQueNoEs2xx_DaNull(int codigo)
    {
        Assert.Null(OfertasLinkedIn.Decidir(DescargaOferta.Fallida(FalloDescarga.CodigoNoValido, codigo, new Uri(Invitado))));
    }

    [Fact]
    public void Decidir_UnMuroDeInicioDeSesion_DaNull()
    {
        Assert.Null(OfertasLinkedIn.Decidir(Descarga(Ficha("login.html")) with { UrlFinal = new Uri("https://www.linkedin.com/authwall") }));
    }
}
