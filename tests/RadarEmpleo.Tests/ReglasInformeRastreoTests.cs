using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Rastreos;

namespace RadarEmpleo.Tests;

/// <summary>
/// Las reglas puras del rastreo lanzado desde la app: <see cref="ReglasInformeRastreo"/> (tamaño del informe, enlaces de
/// fuera de los portales y ofertas que no se dan por buenas), <see cref="DominiosRastreo.EsDeLaLista"/> y, de
/// <see cref="ManejadorRastreo"/>, la fecha «desde» y el resumen. Datos inventados.
/// </summary>
public class ReglasInformeRastreoTests
{
    private const string DeLever = "https://jobs.lever.co/empresa-ficticia/1";
    private const string DeInfojobs = "https://www.infojobs.net/oferta-inventada/2";

    [Fact]
    public void CabeEnElTamano_Hasta200KBEnUtf8()
    {
        Assert.Equal(204_800, ReglasInformeRastreo.TamanoMaximoBytes);
        Assert.True(ReglasInformeRastreo.CabeEnElTamano(""));
        Assert.True(ReglasInformeRastreo.CabeEnElTamano(new string('a', 204_800)));
        Assert.False(ReglasInformeRastreo.CabeEnElTamano(new string('a', 204_801)));
        // Se cuentan bytes, no letras: «ñ» ocupa dos.
        Assert.True(ReglasInformeRastreo.CabeEnElTamano(new string('ñ', 102_400)));
        Assert.False(ReglasInformeRastreo.CabeEnElTamano(new string('ñ', 102_401)));
    }

    [Theory]
    [InlineData("https://jobs.lever.co/empresa-ficticia/1")]
    [InlineData("https://www.infojobs.net/oferta-inventada/2")]
    [InlineData("https://infojobs.net")]
    [InlineData("https://ES.Indeed.com/viewjob?jk=1")]
    [InlineData("  https://job-boards.eu.greenhouse.io/ficticia/jobs/3  ")]
    [InlineData("https://jobs.lever.co:443/empresa-ficticia/1")]
    public void EsDeLaLista_LosServidoresDeLaListaConHttps_Si(string enlace)
    {
        Assert.True(DominiosRastreo.EsDeLaLista(enlace));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no es un enlace")]
    [InlineData("http://www.infojobs.net/oferta-inventada/2")]
    [InlineData("https://ejemplo.com/ofertas/1")]
    [InlineData("https://www.linkedin.com/jobs/view/1")]
    [InlineData("https://otro.jobs.lever.co/x")]
    [InlineData("https://jobs.lever.co.otro.example/x")]
    [InlineData("https://jobs.lever.co@otro.example/x")]
    [InlineData("https://otro.example/?u=https://jobs.lever.co/x")]
    [InlineData("https://jobs.lever.co:8443/x")]
    [InlineData("https://jobs.lever.co./x")]
    [InlineData("ftp://jobs.lever.co/x")]
    [InlineData("jobs.lever.co/x")]
    [InlineData("//jobs.lever.co/x")]
    public void EsDeLaLista_LoDemas_No(string? enlace)
    {
        Assert.False(DominiosRastreo.EsDeLaLista(enlace));
    }

    [Fact]
    public void EnlacesDeFuera_SoloLosQueNoSonDeLaLista_SinRepetirYSinLaPuntuacionDelFinal()
    {
        var informe = $"""
            # Rastreo

            - **Alto · Empresa A — Backend** (remoto). {DeLever}
            - **Medio · Empresa B — .NET** https://ejemplo.com/ofertas/9001.
            - [Empresa C](https://otro.example/pagina) y otra vez https://EJEMPLO.com/ofertas/9001/
            Más en http://www.infojobs.net/oferta-inventada/2, sin https.
            """;

        var deFuera = ReglasInformeRastreo.EnlacesDeFuera([informe, DeInfojobs, "https://ejemplo.com/ofertas/9001", "https://fuera.example/3", null]);

        Assert.Equal(
            ["https://ejemplo.com/ofertas/9001", "https://otro.example/pagina", "http://www.infojobs.net/oferta-inventada/2", "https://fuera.example/3"],
            deFuera);
    }

    [Fact]
    public void EnlacesDeFuera_TodoDeLaListaOSinEnlaces_Ninguno()
    {
        Assert.Empty(ReglasInformeRastreo.EnlacesDeFuera([$"- **Alto · A — B** {DeLever}\n- {DeInfojobs}", DeLever, "sin enlaces"]));
        Assert.Empty(ReglasInformeRastreo.EnlacesDeFuera([]));
    }

    [Fact]
    public void OfertasParaRevisar_LasDeFueraDeLaListaYLasQueNoEstanEnLaSalida()
    {
        string[] delInforme = [DeLever, "https://ejemplo.com/ofertas/9001", DeInfojobs, "https://jobs.lever.co/empresa-ficticia/solo-en-el-informe"];
        // La de InfoJobs está en la salida con otra caja y la barra final: es la misma. La 9001 está, pero no es de la lista.
        string[] deLaSalida = [DeLever, "https://ejemplo.com/ofertas/9001", "https://WWW.infojobs.net/oferta-inventada/2/"];

        var paraRevisar = ReglasInformeRastreo.OfertasParaRevisar(delInforme, deLaSalida);

        Assert.Equal(["https://ejemplo.com/ofertas/9001", "https://jobs.lever.co/empresa-ficticia/solo-en-el-informe"], paraRevisar);
    }

    [Fact]
    public void OfertasParaRevisar_SinSalida_Todas_YSiCuadran_Ninguna()
    {
        Assert.Equal([DeLever, DeInfojobs], ReglasInformeRastreo.OfertasParaRevisar([DeLever, DeInfojobs], []));
        Assert.Empty(ReglasInformeRastreo.OfertasParaRevisar([DeLever, DeInfojobs], [DeInfojobs, DeLever]));
        Assert.Empty(ReglasInformeRastreo.OfertasParaRevisar([], [DeLever]));
    }

    /// <summary>Hoy es el 29/11/2026: como mucho se busca desde el 15/11 y nunca desde un día que no ha llegado.</summary>
    [Theory]
    [InlineData(null, "2026-11-15")]
    [InlineData("2026-11-23", "2026-11-23")]
    [InlineData("2026-11-15", "2026-11-15")]
    [InlineData("2026-11-14", "2026-11-15")]
    [InlineData("2025-01-01", "2026-11-15")]
    [InlineData("2026-11-29", "2026-11-29")]
    [InlineData("2026-11-30", "2026-11-29")]
    [InlineData("2027-03-01", "2026-11-29")]
    public void Desde_ElUltimoRastreo_ComoMucho14DiasAtrasYNuncaDespuesDeHoy(string? ultimo, string esperado)
    {
        var desde = ManejadorRastreo.Desde(new DateOnly(2026, 11, 29), ultimo is null ? null : DateOnly.Parse(ultimo));

        Assert.Equal(DateOnly.Parse(esperado), desde);
    }

    /// <summary>Con los cambios de hora de marzo y octubre por medio, siguen siendo 14 días de calendario.</summary>
    [Theory]
    [InlineData("2026-04-05", "2026-03-22")]
    [InlineData("2026-11-01", "2026-10-18")]
    public void Desde_ConUnCambioDeHoraPorMedio_Son14DiasDeCalendario(string hoy, string esperado)
    {
        Assert.Equal(DateOnly.Parse(esperado), ManejadorRastreo.Desde(DateOnly.Parse(hoy), null));
    }

    [Theory]
    [InlineData(12, 0, 0, 0, "12 ofertas nuevas en el rastreo de hoy.")]
    [InlineData(1, 0, 0, 0, "1 oferta nueva en el rastreo de hoy.")]
    [InlineData(0, 0, 0, 0, "Ninguna oferta nueva en el rastreo de hoy.")]
    [InlineData(3, 1, 0, 0, "3 ofertas nuevas en el rastreo de hoy. 1 portal sin revisar.")]
    [InlineData(3, 2, 0, 0, "3 ofertas nuevas en el rastreo de hoy. 2 portales sin revisar.")]
    [InlineData(3, 0, 1, 0, "3 ofertas nuevas en el rastreo de hoy. 1 enlace de fuera de los portales: míralo con cuidado.")]
    [InlineData(1, 2, 3, 2,
        "1 oferta nueva en el rastreo de hoy. 2 portales sin revisar. 3 enlaces de fuera de los portales: míralos con cuidado. He dejado de lado 2 ofertas por su enlace.")]
    [InlineData(0, 0, 1, 1,
        "Ninguna oferta nueva en el rastreo de hoy. 1 enlace de fuera de los portales: míralo con cuidado. He dejado de lado 1 oferta por su enlace.")]
    public void Resumen_DiceLasOfertasYSoloLoQueHay(int ofertas, int portales, int deFuera, int apartadas, string esperado)
    {
        Assert.Equal(esperado, ManejadorRastreo.Resumen(ofertas, portales, deFuera, apartadas));
    }
}
