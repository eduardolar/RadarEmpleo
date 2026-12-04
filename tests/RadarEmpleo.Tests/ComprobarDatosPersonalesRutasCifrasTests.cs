extern alias comprobador;

using comprobador::RadarEmpleo.ComprobarDatosPersonales;

namespace RadarEmpleo.Tests;

/// <summary>
/// Las rutas tapadas aunque el dato lleve espacios duros o cruce «/». Solo datos inventados.
/// </summary>
public sealed partial class ComprobarDatosPersonalesTests
{
    private static Buscador BuscadorReal(params string[] privados) => new(Configuracion.Cargar(ConfigReal), privados);

    [Theory]
    [InlineData("datos/600\u00A0000\u202F000.txt", "datos/6** *** *00.txt")]
    [InlineData("notas/linkedin.com/in/persona-inventada.md", "notas/linkedin.com/in/p******-*********.md")]
    [InlineData("nada/que/tapar.md", "nada/que/tapar.md")]
    public void TaparRuta_BuscaEnLaRutaEnteraYTapaPorPosicion(string ruta, string tapada) =>
        Assert.Equal(tapada, BuscadorReal().TaparRuta(ruta));

    [Fact]
    public void TaparRuta_ConUnDatoPrivadoPartidoPorBarras_LaTapaEntera() =>
        Assert.Equal(Buscador.RutaTapada, BuscadorReal("123456789").TaparRuta("fotos/123/456/789.jpg"));
}
