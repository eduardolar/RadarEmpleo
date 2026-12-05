using RadarEmpleo.Services.Agentes;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="DominiosRastreo.EnlaceConDatos"/>: un enlace de un portal de la lista que lleva datos de más tras la «?» o la
/// «#». Valen el parámetro que identifica la oferta en su portal, con su forma exacta, y los de seguimiento de la lista
/// cerrada con una palabra corta. Datos inventados.
/// </summary>
public class DominiosRastreoTests
{
    [Theory]
    [InlineData("https://jobs.lever.co/acme/123")]
    [InlineData("https://jobs.lever.co/acme/123?")]
    [InlineData("https://jobs.lever.co/acme/123#")]
    [InlineData("https://www.infojobs.net/madrid/oferta-inventada/of-i0123456789abcdef")]
    [InlineData("https://es.indeed.com/viewjob?jk=0123456789abcdef")]
    [InlineData("https://es.indeed.com/viewjob?vjk=0123456789abcdef")]
    [InlineData("https://es.indeed.com/rc/clk?jk=0123456789abcdef&from=serp&vjs=3")]
    [InlineData("https://www.glassdoor.es/job-listing/oferta-inventada.htm?jl=1009876543210")]
    [InlineData("https://www.glassdoor.es/job-listing/oferta-inventada.htm?jl=1009876543210&src=GD_JOB_AD")]
    [InlineData("https://www.glassdoor.es/Empleo/oferta.htm?jobListingId=1009876543210")]
    [InlineData("https://glassdoor.es/job-listing/oferta-inventada.htm?jl=1")]
    [InlineData("https://job-boards.greenhouse.io/ficticia?gh_jid=4000001")]
    [InlineData("https://job-boards.greenhouse.io/embed/job_app?for=empresa-ficticia&token=4000001")]
    [InlineData("https://boards.greenhouse.io/ficticia/jobs/4000001")]
    [InlineData("https://www.infojobs.net/madrid/oferta-inventada/of-i0123?applicationOrigin=search-new")]
    [InlineData("https://es.jooble.org/desc/1234567890?ckey=desarrollador+net&pos=2&page=1&sid=abc123&rgn=-1")]
    [InlineData("https://jobs.lever.co/acme/123?lever-source=LinkedIn&lever-origin=applied")]
    [InlineData("https://jobs.ashbyhq.com/acme/123?utm_source=linkedin&utm_medium=jobs")]
    [InlineData("https://apply.workable.com/acme/j/ABC123/?utm_campaign=ofertas&sortBy=date")]
    // De fuera de la lista: ese ya se aparta por ser de fuera, no por llevar datos.
    [InlineData("https://ejemplo.com/ofertas/1?d=salario")]
    [InlineData(null)]
    [InlineData("no es un enlace")]
    public void SinDatosDeMasOFueraDeLaLista_No(string? enlace)
    {
        Assert.False(DominiosRastreo.EnlaceConDatos(enlace));
    }

    [Theory]
    [InlineData("https://jobs.lever.co/acme/123?d=salario-minimo-32000")]
    [InlineData("https://jobs.lever.co/acme/123#salario-minimo-32000")]
    [InlineData("https://www.infojobs.net/oferta-inventada/of-i1?jk=0123456789abcdef")]
    // El parámetro de la oferta, pero con datos en el valor, repetido, con otro o en otro portal.
    [InlineData("https://es.indeed.com/viewjob?jk=salario-minimo-32000")]
    [InlineData("https://es.indeed.com/viewjob?jk=0123456789ABCDEF")]
    [InlineData("https://es.indeed.com/viewjob?jk=0123456789abcdef&d=1")]
    [InlineData("https://es.indeed.com/viewjob?jk=0123456789abcdef&jk=0123456789abcdef")]
    [InlineData("https://es.indeed.com/viewjob?jk=0123456789abcdef#d=1")]
    [InlineData("https://es.indeed.com/viewjob?JK=0123456789abcdef")]
    [InlineData("https://es.indeed.com/viewjob?jk")]
    [InlineData("https://www.glassdoor.es/job-listing/x.htm?jl=1-salario")]
    [InlineData("https://www.glassdoor.es/job-listing/x.htm?jl=1%20salario")]
    [InlineData("https://job-boards.greenhouse.io/ficticia?gh_jid=4000001&gh_src=abc")]
    [InlineData("https://job-boards.greenhouse.io/ficticia/jobs/4000001?gh_src=abc#app")]
    [InlineData("https://jobs.lever.co/acme/123?jl=1")]
    // La pareja de Greenhouse: uno sin el otro, o en otro portal.
    [InlineData("https://job-boards.greenhouse.io/embed/job_app?for=empresa-ficticia")]
    [InlineData("https://job-boards.greenhouse.io/embed/job_app?token=4000001")]
    [InlineData("https://job-boards.greenhouse.io/embed/job_app?for=Salario%2032000&token=4000001")]
    [InlineData("https://jobs.lever.co/acme/123?for=empresa-ficticia&token=4000001")]
    // Los de seguimiento: con un valor que no es una palabra corta, repetidos, sin valor o demasiados.
    [InlineData("https://jobs.lever.co/acme/123?lever-source=Salario%2032000%20euros")]
    [InlineData("https://jobs.ashbyhq.com/acme/123?utm_source=" + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("https://jobs.ashbyhq.com/acme/123?utm_source=a&utm_source=b")]
    [InlineData("https://jobs.ashbyhq.com/acme/123?utm_source")]
    [InlineData("https://jobs.ashbyhq.com/acme/123?utm_=x")]
    [InlineData("https://jobs.ashbyhq.com/acme/123?utm_source=a&&utm_medium=b")]
    [InlineData("https://es.jooble.org/desc/1?ckey=a&pos=1&page=1&sid=1&rgn=1&from=a&src=a&vjs=1&sortBy=a")]
    public void ConDatosDeMas_Si(string enlace)
    {
        Assert.True(DominiosRastreo.EnlaceConDatos(enlace));
    }

    [Fact]
    public void ParametrosDeSeguimiento_ListaCerrada()
    {
        Assert.Equal(12, DominiosRastreo.ParametrosDeSeguimiento.Count);
        Assert.True(DominiosRastreo.ParametrosDeSeguimiento.SetEquals(
            ["from", "vjs", "src", "lever-source", "lever-origin", "applicationOrigin", "page", "sortBy", "ckey", "rgn", "pos", "sid"]));
    }
}
