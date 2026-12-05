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
    [InlineData("https://usuario@jobs.lever.co/x")]
    [InlineData("https://usuario:clave@www.infojobs.net/x")]
    [InlineData(@"https://jobs.lever.co\@otro.example/x")]
    [InlineData(@"https://otro.example\jobs.lever.co/x")]
    [InlineData(@"https:\\jobs.lever.co\x")]
    // IDN: una «о» cirílica en «jobs» y una «ı» sin punto en «infojobs» no son los servidores de la lista.
    [InlineData("https://j\u043Ebs.lever.co/x")]
    [InlineData("https://www.\u0131nfojobs.net/x")]
    [InlineData("https://xn--jbs-5cd.lever.co/x")]
    [InlineData("https://jobs.lever.co\u3002otro.example/x")]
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

    [Theory]
    [InlineData(@"search-ms:query=cv&crumb=location:\\otro.example\cv", @"search-ms:query=cv&crumb=location:\\otro.example\cv")]
    [InlineData("[la oferta](ms-word:ofe|u|https://otro.example/cv.docx)", "ms-word:ofe|u|https://otro.example/cv.docx")]
    [InlineData("<a href=\"ms-excel:ofv|u|https://otro.example/a.xlsx\">la oferta</a>", "ms-excel:ofv|u|https://otro.example/a.xlsx")]
    [InlineData("Ver file://otro.example/compartida/cv.docx.", "file://otro.example/compartida/cv.docx")]
    [InlineData("[x](data:text/html,hola)", "data:text/html,hola")]
    [InlineData("[x](vbscript:msgbox)", "vbscript:msgbox")]
    [InlineData("[x](SEARCH-MS:query=cv)", "SEARCH-MS:query=cv")]
    [InlineData("<a href=\"&#115;earch-ms:query=cv\">x</a>", "search-ms:query=cv")]
    [InlineData("<a href=\"ms-word&#58;ofe\">x</a>", "ms-word:ofe")]
    [InlineData("<a href=\"ms-word&#58ofe\">x</a>", "ms-word:ofe")]
    [InlineData("<a href=\"ms-word&#x3Aofe\">x</a>", "ms-word:ofe")]
    [InlineData("<a href=\"ms-word&colon;ofe\">x</a>", "ms-word:ofe")]
    [InlineData("<a href=\"&#115earch-ms&colon;query=cv\">x</a>", "search-ms:query=cv")]
    [InlineData("<a href=\"ms-wo&Tab;rd:ofe\">x</a>", "ms-word:ofe")]
    [InlineData("<a href=\"file&colon;&sol;&sol;otro.example/cv\">x</a>", "file://otro.example/cv")]
    [InlineData("Escribe a mailto:rrhh@empresa.example", "mailto:rrhh@empresa.example")]
    [InlineData("Carpeta en smb://otro.example/compartida/cv.docx", "smb://otro.example/compartida/cv.docx")]
    [InlineData("<ftp://otro.example/cv_2026.docx>", "ftp://otro.example/cv_2026.docx")]
    [InlineData("[x](ms-officecmd:abrir)", "ms-officecmd:abrir")]
    public void EnlacesDeFuera_CualquierOtroEsquema_EsDeFuera(string texto, string esperado)
    {
        Assert.Equal([esperado], ReglasInformeRastreo.EnlacesDeFuera([$"- **Alto · A — B** {DeLever}\n{texto}"]));
    }

    [Theory]
    [InlineData("- **Alto:** remoto. Pega: sin salario. Horario: 9:00-14:00, a las 11:30h. Nota:")]
    [InlineData("**Encaje:**_medio_ (C#: sí)")]
    [InlineData("Salario:40k")]
    [InlineData("Modalidad:remoto")]
    [InlineData("Ref:ABC123")]
    [InlineData("Stack:C#")]
    [InlineData("Java/Kotlin:senior")]
    [InlineData("Madrid (UTC+1:00)")]
    [InlineData("Búsqueda:remoto, Fichero:cv")]
    public void EnlacesDeFuera_LosDosPuntosDeUnaFrase_NoSonEnlaces(string texto)
    {
        Assert.Empty(ReglasInformeRastreo.EnlacesDeFuera([texto]));
    }

    [Theory]
    [InlineData("search-ms:query=cv")]
    [InlineData("ms-word:ofe|u|https://jobs.lever.co/empresa-ficticia/1")]
    [InlineData("file://jobs.lever.co/x")]
    public void MotivoParaApartar_UnEnlaceConOtroEsquema_SeAparta(string enlace)
    {
        var deLaSalida = ReglasInformeRastreo.ParaCruzar([enlace, DeLever]);

        Assert.Equal(ReglasInformeRastreo.MotivoEnlaceDeFuera, ReglasInformeRastreo.MotivoParaApartar(enlace, deLaSalida));
        Assert.Equal(ReglasInformeRastreo.MotivoEnlaceDeFuera, ReglasInformeRastreo.MotivoParaApartar(enlace, null));
    }

    [Fact]
    public void MotivoParaApartar_PrimeroElEnlaceDeFuera_LuegoSiHaySalidaYSiEstaEnElla()
    {
        // La de InfoJobs está en la salida con otra caja y la barra final: es la misma. La 9001 está, pero no es de la lista.
        var deLaSalida = ReglasInformeRastreo.ParaCruzar([DeLever, "https://ejemplo.com/ofertas/9001", "https://WWW.infojobs.net/oferta-inventada/2/", "no es un enlace"]);

        Assert.Null(ReglasInformeRastreo.MotivoParaApartar(DeLever, deLaSalida));
        Assert.Null(ReglasInformeRastreo.MotivoParaApartar(DeInfojobs, deLaSalida));
        Assert.Equal("El enlace no es de un portal conocido: ábrelo con cuidado.",
            ReglasInformeRastreo.MotivoParaApartar("https://ejemplo.com/ofertas/9001", deLaSalida));
        Assert.Equal("No estaba en la respuesta de Claude.",
            ReglasInformeRastreo.MotivoParaApartar("https://jobs.lever.co/empresa-ficticia/solo-en-el-informe", deLaSalida));
        Assert.Equal(ReglasInformeRastreo.MotivoNoEstaEnLaRespuesta, ReglasInformeRastreo.MotivoParaApartar(DeLever, ReglasInformeRastreo.ParaCruzar([])));
    }

    /// <summary>La ejecución corrió el 16/11/2026 de las 11:00 a las 11:20 (UTC).</summary>
    [Theory]
    [InlineData("11:00:00", true)]
    [InlineData("11:10:00", true)]
    [InlineData("11:20:00", true)]
    [InlineData("10:58:00", true)]
    [InlineData("11:22:00", true)]
    [InlineData("10:57:59", false)]
    [InlineData("11:22:01", false)]
    [InlineData("09:00:00", false)]
    [InlineData("18:00:00", false)]
    public void EsDeLaEjecucion_SoloSiElArchivoSeModificoMientrasCorria_ConDosMinutosDeMargen(string hora, bool esperado)
    {
        var dia = new DateTime(2026, 11, 16, 0, 0, 0, DateTimeKind.Utc);
        var modificado = dia + TimeSpan.Parse(hora);

        Assert.Equal(esperado, ReglasInformeRastreo.EsDeLaEjecucion(modificado, dia.AddHours(11), dia.AddHours(11).AddMinutes(20), dia.AddDays(3)));
    }

    [Fact]
    public void EsDeLaEjecucion_EnCursoHastaAhora_YSinFechaOSinEmpezar_No()
    {
        var inicio = new DateTime(2026, 11, 16, 11, 0, 0, DateTimeKind.Utc);
        var ahora = inicio.AddMinutes(10);

        Assert.True(ReglasInformeRastreo.EsDeLaEjecucion(inicio.AddMinutes(9), inicio, null, ahora));
        Assert.True(ReglasInformeRastreo.EsDeLaEjecucion(ahora.AddMinutes(2), inicio, null, ahora));
        Assert.False(ReglasInformeRastreo.EsDeLaEjecucion(ahora.AddMinutes(3), inicio, null, ahora));
        Assert.False(ReglasInformeRastreo.EsDeLaEjecucion(null, inicio, null, ahora));
        // Cancelada en la cola: nunca empezó, así que no pudo escribir nada.
        Assert.False(ReglasInformeRastreo.EsDeLaEjecucion(inicio, null, inicio, ahora));
        Assert.Equal(TimeSpan.FromMinutes(2), ReglasInformeRastreo.MargenFechaInforme);
    }

    [Fact]
    public void MotivoParaApartar_SinSalidaQueValga_Todas()
    {
        Assert.Equal("El rastreo no terminó bien y nadie ha comprobado esta oferta.", ReglasInformeRastreo.MotivoParaApartar(DeLever, null));
        // El enlace de fuera se dice antes: es lo que más importa.
        Assert.Equal(ReglasInformeRastreo.MotivoEnlaceDeFuera, ReglasInformeRastreo.MotivoParaApartar("https://ejemplo.com/ofertas/9001", null));
    }

    [Fact]
    public void LosMotivos_CabenEnLaColumna()
    {
        Assert.All(
            new[] { ReglasInformeRastreo.MotivoEnlaceDeFuera, ReglasInformeRastreo.MotivoNoEstaEnLaRespuesta, ReglasInformeRastreo.MotivoRastreoSinTerminar },
            m => Assert.InRange(m.Length, 1, RadarEmpleo.Domain.OfertaRastreo.LargoMotivoApartada));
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
    [InlineData(12, 0, 0, 0, 0, "12 ofertas nuevas en el rastreo de hoy.")]
    [InlineData(1, 0, 0, 0, 0, "1 oferta nueva en el rastreo de hoy.")]
    [InlineData(0, 0, 0, 0, 0, "Ninguna oferta nueva en el rastreo de hoy.")]
    [InlineData(3, 1, 0, 0, 0, "3 ofertas nuevas en el rastreo de hoy. 1 portal sin revisar.")]
    [InlineData(3, 2, 0, 0, 0, "3 ofertas nuevas en el rastreo de hoy. 2 portales sin revisar.")]
    [InlineData(3, 0, 1, 0, 0, "3 ofertas nuevas en el rastreo de hoy. 1 enlace de fuera de los portales: míralo con cuidado.")]
    [InlineData(1, 2, 3, 2, 0,
        "1 oferta nueva en el rastreo de hoy. 2 portales sin revisar. 3 enlaces de fuera de los portales: míralos con cuidado. 2 ofertas apartadas porque su enlace no es de un portal conocido o lleva datos de más: míralas antes de descartarlas.")]
    [InlineData(0, 0, 1, 1, 0,
        "Ninguna oferta nueva en el rastreo de hoy. 1 enlace de fuera de los portales: míralo con cuidado. 1 oferta apartada porque su enlace no es de un portal conocido o lleva datos de más: mírala antes de descartarla.")]
    [InlineData(2, 0, 0, 0, 1,
        "2 ofertas nuevas en el rastreo de hoy. 1 oferta apartada que no estaba en la respuesta de Claude: mírala antes de descartarla.")]
    [InlineData(2, 0, 1, 1, 3,
        "2 ofertas nuevas en el rastreo de hoy. 1 enlace de fuera de los portales: míralo con cuidado. 1 oferta apartada porque su enlace no es de un portal conocido o lleva datos de más: mírala antes de descartarla. 3 ofertas apartadas que no estaban en la respuesta de Claude: míralas antes de descartarlas.")]
    public void Resumen_DiceLasOfertasYSoloLoQueHay(int ofertas, int portales, int deFuera, int porEnlace, int sinRespuesta, string esperado)
    {
        var resumen = ManejadorRastreo.Resumen(ofertas, portales, deFuera, porEnlace, sinRespuesta);

        Assert.Equal(esperado, resumen);
        Assert.InRange(resumen.Length, 1, RadarEmpleo.Domain.EjecucionAgente.LargoResumen);
    }
}
