extern alias comprobador;

using System.Runtime.InteropServices;
using comprobador::RadarEmpleo.ComprobarDatosPersonales;

namespace RadarEmpleo.Tests;

/// <summary>
/// Las rutas tapadas aunque el dato lleve espacios duros o cruce «/», las cifras de la lista privada solo en grupos enteros
/// (y nunca las cortas), el prefijo +34 y los textos que git marca como binarios en el historial. Solo datos inventados.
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
    public void TaparRuta_DosPatronesQueSeSolapan_TapaLaUnionEntera() =>
        Assert.Equal("datos/1********@*****.*om/a", BuscadorReal().TaparRuta("datos/12345678Z@gmail.com/a"));

    [Fact]
    public void TaparRuta_ConUnDatoPrivadoPartidoPorBarras_LaTapaEntera() =>
        Assert.Equal(Buscador.RutaTapada, BuscadorReal("123456789").TaparRuta("fotos/123/456/789.jpg"));

    [Theory]
    [InlineData("CP 280015.", true)]
    [InlineData("código: 280 015", true)]
    [InlineData("12800151", false)]
    [InlineData("versión 3.280.015", false)]
    [InlineData("<svg viewBox=\"0 0 1.280015 2\">", false)]
    [InlineData("<path d=\"M2 8 0 0 1 5\"/>", false)]
    [InlineData("<path d=\"M28 0 0 15\"/>", false)]
    public void ListaPrivada_Cifras_SoloEnGruposEnteros(string texto, bool sale) =>
        Assert.Equal(sale ? ["a.md:1 · lista privada"] : [], Buscar("a.md", texto, "280015"));

    [Fact]
    public void ListaPrivada_CifrasCortas_SeIgnoranConUnAvisoQueNoDiceCuales()
    {
        var (codigo, lineas) = RevisarCarpetaConTexto("Madrid 28001", "28001\nPersona Inventada");

        Assert.Equal(0, codigo);
        Assert.Equal(["Aviso: 1 entradas de la lista privada son solo cifras y tienen menos de 6: no se buscan.", "Sin datos personales."], lineas);
    }

    [Theory]
    [InlineData("0034123456789")]
    [InlineData("+34 123456789")]
    public void ListaPrivada_ConPrefijo34_SeBuscaTambienSinEl(string entrada) =>
        Assert.Contains("a.md:1 · lista privada", Buscar("a.md", "referencia 123 456 789", entrada));

    [Theory]
    [InlineData("+34-123-456-789", true)]
    [InlineData("0034.123.456.789", true)]
    [InlineData("+34123456789", true)]
    [InlineData("tel. 34 123 456 789", true)]
    [InlineData("v1.34.123456789", false)]
    [InlineData("5034-123456789", false)]
    public void ListaPrivada_ConUnPrefijoPegadoEnElTexto_LaEncuentra(string texto, bool sale) =>
        Assert.Equal(sale ? ["a.md:1 · lista privada"] : [], Buscar("a.md", texto, "123456789"));

    [Fact]
    public void Historial_UnTextoMarcadoComoBinario_TambienSeLee()
    {
        var repo = Repo();
        Escribir(repo, ".gitattributes", "*.dat -diff\n");
        Escribir(repo, "a.dat", "nada\n600 000 000\n");
        var primero = Commit(repo, "Uno");
        var blob = Git(repo, "rev-parse", "--short=7", $"{primero}:a.dat").Trim();

        // El diff no lo enseña (-diff): se lee su blob, como el de un binario.
        Assert.Equal([Aviso, $"{blob}:a.dat:2 · teléfono · 6** *** *00", "1 posibles datos personales.", Consola.FinHistorial], Historial(repo));
    }

    private (int Codigo, string[] Lineas) RevisarCarpetaConTexto(string texto, string privados)
    {
        var carpeta = Path.Combine(_temporal, "texto");
        Directory.CreateDirectory(carpeta);
        File.WriteAllText(Path.Combine(carpeta, "a.txt"), texto);
        var salida = new StringWriter();
        var codigo = Consola.Ejecutar(["carpeta", carpeta, "--config", ConfigReal], salida, privados);
        return (codigo, Lineas(salida));
    }
}

/// <summary><c>[Fact]</c> que quita permisos a un archivo: con root no se puede probar (root lo lee igual) y sale omitido.</summary>
public sealed class FactSinRootAttribute : FactAttribute
{
    public FactSinRootAttribute() =>
        Skip = !OperatingSystem.IsWindows() && geteuid() == 0 ? "Con root se pueden leer los archivos sin permiso: no se puede probar." : null;

    [DllImport("libc")]
    private static extern uint geteuid();
}
