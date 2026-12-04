using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary><see cref="LinkedIn"/>: qué enlaces son ofertas de LinkedIn y su versión para invitados.</summary>
public class LinkedInTests
{
    [Theory]
    [InlineData("https://www.linkedin.com/jobs/view/4123456789", "4123456789")]
    [InlineData("https://www.linkedin.com/jobs/view/4123456789/", "4123456789")]
    [InlineData("https://es.linkedin.com/jobs/view/4123456789/?refId=abc&trackingId=x%3D%3D", "4123456789")]
    [InlineData("https://es.linkedin.com/jobs/view/desarrollador-net-senior-at-empresa-ficticia-4123456789", "4123456789")]
    [InlineData("https://www.linkedin.com/comm/jobs/view/4123456789?trk=correo", "4123456789")]
    [InlineData("http://linkedin.com/jobs/view/4123456789", "4123456789")]
    [InlineData("www.linkedin.com/jobs/view/4123456789", "4123456789")]
    [InlineData("https://WWW.LINKEDIN.COM/jobs/view/4123456789", "4123456789")]
    [InlineData("https://www.linkedin.com/jobs/search/?currentJobId=4123456789&keywords=.net", "4123456789")]
    [InlineData("https://es.linkedin.com/jobs/collections/recommended/?currentJobId=4123456789", "4123456789")]
    public void IdOferta_UnaOfertaDeLinkedIn_DaSuId(string enlace, string id)
    {
        Assert.Equal(id, LinkedIn.IdOferta(enlace));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no es un enlace")]
    [InlineData("https://empleo.ejemplo.es/jobs/view/4123456789")]
    [InlineData("https://linkedin.com.ejemplo.es/jobs/view/4123456789")]
    [InlineData("https://otrolinkedin.com/jobs/view/4123456789")]
    [InlineData("https://www.linkedin.com/jobs/view/")]
    [InlineData("https://www.linkedin.com/jobs/view/desarrollador-net")]
    [InlineData("https://www.linkedin.com/jobs/view/123")]
    [InlineData("https://www.linkedin.com/jobs/view/4123456789abc")]
    [InlineData("https://www.linkedin.com/jobs/search/?currentJobId=4123456789%2F..%2Fadmin")]
    [InlineData("https://www.linkedin.com/feed/?currentJobId=4123456789")]
    [InlineData("https://www.linkedin.com/in/persona-ficticia")]
    [InlineData("https://www.linkedin.com:8443/jobs/view/4123456789")]
    [InlineData("https://yo@www.linkedin.com/jobs/view/4123456789")]
    public void IdOferta_LoQueNoEsUnaOfertaDeLinkedIn_DaNull(string? enlace)
    {
        Assert.Null(LinkedIn.IdOferta(enlace));
    }

    [Fact]
    public void UrlInvitado_VaAlHostFijoConElId()
    {
        Assert.Equal("https://www.linkedin.com/jobs-guest/jobs/api/jobPosting/4123456789", LinkedIn.UrlInvitado("4123456789"));
        Assert.Throws<ArgumentException>(() => LinkedIn.UrlInvitado("4123456789/../../admin"));
        Assert.Throws<ArgumentException>(() => LinkedIn.UrlInvitado("4123456789\n"));
    }

    [Theory]
    [InlineData("https://www.linkedin.com/jobs/view/4123456789%0A")]
    [InlineData("https://www.linkedin.com/jobs/view/desarrollador-4123456789%0A")]
    [InlineData("https://www.linkedin.com/jobs/search/?currentJobId=4123456789%0A")]
    public void IdOferta_ConUnSaltoDeLineaDetrasDelId_DaNull(string enlace)
    {
        Assert.Null(LinkedIn.IdOferta(enlace));
    }

    [Theory]
    [InlineData("https://www.linkedin.com/jobs-guest/jobs/api/jobPosting/1", true)]
    [InlineData("https://WWW.LINKEDIN.COM/authwall", true)]
    [InlineData("https://es.linkedin.com/jobs/view/4123456789", false)]
    [InlineData("https://www.linkedin.com.ejemplo.es/", false)]
    public void EsDelHostInvitado_SoloElHostExacto(string url, bool esperado)
    {
        Assert.Equal(esperado, LinkedIn.EsDelHostInvitado(new Uri(url)));
    }
}
