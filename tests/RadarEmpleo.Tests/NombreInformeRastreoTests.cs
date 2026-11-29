using RadarEmpleo.Domain;
using RadarEmpleo.Services.Rastreos;

namespace RadarEmpleo.Tests;

/// <summary><see cref="NombreInformeRastreo"/>: el nombre del informe de un rastreo lanzado desde la app.</summary>
public class NombreInformeRastreoTests
{
    private static readonly DateOnly Hoy = new(2026, 11, 16);

    // ---------------------------------------------------------------- la regla del nombre

    [Theory]
    [InlineData("rastreo_2026-11-16.md")]
    [InlineData("rastreo_2026-11-16_1.md")]
    [InlineData("rastreo_2026-11-16_2.md")]
    [InlineData("rastreo_2026-11-16_10.md")]
    [InlineData("rastreo_2026-11-16_999.md")]
    [InlineData("RASTREO_2026-11-16_3.MD")]
    public void Fecha_NombreValido_ElDiaDelNombre(string nombre)
    {
        Assert.Equal(Hoy, NombreInformeRastreo.Fecha(nombre));
        Assert.True(NombreInformeRastreo.EsValido(nombre));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("rastreo_2026-11-16_0.md")]
    [InlineData("rastreo_2026-11-16_01.md")]
    [InlineData("rastreo_2026-11-16_007.md")]
    [InlineData("rastreo_2026-11-16_1234.md")]
    [InlineData("rastreo_2026-11-16_.md")]
    [InlineData("rastreo_2026-11-16_dos.md")]
    [InlineData("rastreo_2026-11-16_٢.md")]
    [InlineData("rastreo_٢٠٢٦-11-16.md")]
    [InlineData("rastreo_2026-02-30.md")]
    [InlineData("rastreo_2026-11-16.json")]
    [InlineData("rastreo_2026-11-16.md\n")]
    [InlineData("rastreos/rastreo_2026-11-16.md")]
    [InlineData("rastreo_*.md")]
    [InlineData("raſtreo_2026-11-16.md")]
    public void Fecha_NombreNoValido_Null(string? nombre)
    {
        Assert.Null(NombreInformeRastreo.Fecha(nombre));
        Assert.False(NombreInformeRastreo.EsValido(nombre));
    }

    // ---------------------------------------------------------------- el siguiente nombre libre

    [Fact]
    public void Siguiente_SinInformes_ElDelDia()
    {
        Assert.Equal("rastreo_2026-11-16.md", NombreInformeRastreo.Siguiente(Hoy, []));
    }

    [Fact]
    public void Siguiente_DiaYMesDeUnaCifra_ConCeroDelante()
    {
        Assert.Equal("rastreo_2026-03-05.md", NombreInformeRastreo.Siguiente(new DateOnly(2026, 3, 5), []));
    }

    [Fact]
    public void Siguiente_SoloDeOtrosDias_ElDelDia()
    {
        Assert.Equal("rastreo_2026-11-16.md",
            NombreInformeRastreo.Siguiente(Hoy, ["rastreos/rastreo_2026-11-09.md", "rastreos/rastreo_2026-11-17.md"]));
    }

    [Fact]
    public void Siguiente_YaHayUnoDelDia_ElSegundo()
    {
        Assert.Equal("rastreo_2026-11-16_2.md", NombreInformeRastreo.Siguiente(Hoy, ["rastreos/rastreo_2026-11-16.md"]));
    }

    [Fact]
    public void Siguiente_YaHayDos_ElTercero()
    {
        Assert.Equal("rastreo_2026-11-16_3.md",
            NombreInformeRastreo.Siguiente(Hoy, ["rastreo_2026-11-16_2.md", "rastreo_2026-11-16.md"]));
    }

    [Fact]
    public void Siguiente_HuecoEnLaNumeracion_ElPrimeroLibre()
    {
        Assert.Equal("rastreo_2026-11-16_3.md",
            NombreInformeRastreo.Siguiente(Hoy, ["rastreo_2026-11-16.md", "rastreo_2026-11-16_2.md", "rastreo_2026-11-16_4.md"]));
    }

    [Theory]
    [InlineData("rastreos/RASTREO_2026-11-16.MD")]
    [InlineData("rastreos/rastreo_2026-11-16.json")]
    [InlineData(@"rastreos\rastreo_2026-11-16.md")]
    [InlineData("rastreo_2026-11-16")]
    public void Siguiente_OcupadoConOtrasMayusculasExtensionOBarra_ElSegundo(string existente)
    {
        Assert.Equal("rastreo_2026-11-16_2.md", NombreInformeRastreo.Siguiente(Hoy, [existente]));
    }

    [Fact]
    public void Siguiente_ElSegundoSoloEnJson_ElTercero()
    {
        Assert.Equal("rastreo_2026-11-16_3.md",
            NombreInformeRastreo.Siguiente(Hoy, ["rastreos/rastreo_2026-11-16.md", "rastreos/RASTREO_2026-11-16_2.JSON"]));
    }

    [Theory]
    [InlineData("rastreos/rastreo_2026-11-16.md.bak")]
    [InlineData("rastreos/rastreo_2026-11-16_2.md")]
    [InlineData("rastreos/copia_rastreo_2026-11-16.md")]
    public void Siguiente_NombresQueNoOcupanElDelDia_ElDelDia(string existente)
    {
        Assert.Equal("rastreo_2026-11-16.md", NombreInformeRastreo.Siguiente(Hoy, [existente]));
    }

    [Fact]
    public void Siguiente_TodosOcupados_ReglaNegocioSinCrearNada()
    {
        var existentes = Enumerable.Range(2, NombreInformeRastreo.MaximoPorDia - 1)
            .Select(n => $"rastreo_2026-11-16_{n}.md")
            .Append("rastreo_2026-11-16.md")
            .ToList();

        var error = Assert.Throws<ReglaNegocioException>(() => NombreInformeRastreo.Siguiente(Hoy, existentes));

        Assert.Equal("Ya hay 999 informes de rastreo de hoy en la carpeta rastreos: aparta alguno antes de lanzar otro.", error.Message);
    }

    [Fact]
    public void Siguiente_ElUltimoLibre_El999()
    {
        var existentes = Enumerable.Range(2, NombreInformeRastreo.MaximoPorDia - 2)
            .Select(n => $"rastreo_2026-11-16_{n}.md")
            .Append("rastreo_2026-11-16.md");

        Assert.Equal("rastreo_2026-11-16_999.md", NombreInformeRastreo.Siguiente(Hoy, existentes));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Siguiente_LoQueDaLoLeeElAnalizadorConSuFecha(int yaHay)
    {
        var existentes = new List<string>();
        for (var i = 0; i < yaHay; i++) existentes.Add("rastreos/" + NombreInformeRastreo.Siguiente(Hoy, existentes));
        var ruta = "rastreos/" + NombreInformeRastreo.Siguiente(Hoy, existentes);

        var analisis = AnalizadorRastreo.AnalizarInforme(ruta, "- **A — B** https://ejemplo.com/o/1");

        Assert.Empty(analisis.Avisos);
        Assert.Equal(Hoy, Assert.Single(analisis.Rastreos).Fecha);
    }

    [Fact]
    public void AParametros_YDeParametros_GuardanYLeenElNombre()
    {
        var json = NombreInformeRastreo.AParametros("rastreo_2026-11-16_2.md");

        Assert.Equal("""{"informe":"rastreo_2026-11-16_2.md"}""", json);
        Assert.Equal("rastreo_2026-11-16_2.md", NombreInformeRastreo.DeParametros(json));
        Assert.InRange(NombreInformeRastreo.AParametros("rastreo_2026-11-16_999.md").Length, 1, RadarEmpleo.Domain.EjecucionAgente.LargoParametros);
        Assert.Throws<ArgumentException>(() => NombreInformeRastreo.AParametros("../ofertas-enviadas.md"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("no es json")]
    [InlineData("[]")]
    [InlineData("""{"candidaturaId":12}""")]
    [InlineData("""{"informe":12}""")]
    [InlineData("""{"informe":"../ofertas-enviadas.md"}""")]
    [InlineData("""{"informe":"rastreos/rastreo_2026-11-16.md"}""")]
    [InlineData("""{"Informe":"rastreo_2026-11-16.md"}""")]
    public void DeParametros_LoQueNoEsUnNombreDeLaApp_Null(string? json)
    {
        Assert.Null(NombreInformeRastreo.DeParametros(json));
    }
}
