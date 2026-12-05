using RadarEmpleo.Services.Agentes;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="DominiosRastreo.EnlaceConDatos"/>: un enlace de un portal de la lista que lleva datos de más tras la «?» o la
/// «#». Solo vale el parámetro que identifica la oferta en su portal, con su forma exacta. Datos inventados.
/// </summary>
public class DominiosRastreoTests
{
    [Theory]
    [InlineData("https://jobs.lever.co/acme/123")]
    [InlineData("https://jobs.lever.co/acme/123?")]
    [InlineData("https://jobs.lever.co/acme/123#")]
    [InlineData("https://www.infojobs.net/madrid/oferta-inventada/of-i0123456789abcdef")]
    [InlineData("https://es.indeed.com/viewjob?jk=0123456789abcdef")]
    [InlineData("https://www.glassdoor.es/job-listing/oferta-inventada.htm?jl=1009876543210")]
    [InlineData("https://glassdoor.es/job-listing/oferta-inventada.htm?jl=1")]
    [InlineData("https://job-boards.greenhouse.io/ficticia?gh_jid=4000001")]
    [InlineData("https://boards.greenhouse.io/ficticia/jobs/4000001")]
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
    [InlineData("https://jobs.ashbyhq.com/acme/123?utm_source=x")]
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
    public void ConDatosDeMas_Si(string enlace)
    {
        Assert.True(DominiosRastreo.EnlaceConDatos(enlace));
    }
}
