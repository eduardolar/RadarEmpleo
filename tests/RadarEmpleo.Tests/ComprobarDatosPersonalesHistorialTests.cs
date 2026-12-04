extern alias comprobador;

using comprobador::RadarEmpleo.ComprobarDatosPersonales;

namespace RadarEmpleo.Tests;

/// <summary>
/// El modo historial con lo que confunde a un lector de diffs ingenuo: líneas añadidas que empiezan por «++ », «\r»
/// sueltos, fusiones con contenido propio y rutas con datos. Solo informa: siempre sale con 0.
/// </summary>
public sealed partial class ComprobarDatosPersonalesTests
{
    private string[] Historial(string repo)
    {
        var salida = new StringWriter();
        Assert.Equal(0, Consola.Ejecutar(["historial", "--repo", repo, "--config", ConfigReal], salida, null));
        return Lineas(salida);
    }

    private string Commit(string repo, string mensaje)
    {
        Git(repo, "add", ".");
        Git(repo, "commit", "-q", "-m", mensaje);
        return Git(repo, "rev-parse", "--short", "HEAD").Trim();
    }

    [Fact]
    public void Historial_UnaLineaAnadidaQueEmpiezaPorMasMas_NoSeTomaPorCabecera()
    {
        var repo = Repo();
        Escribir(repo, "a.txt", "-- quitada\n");
        Commit(repo, "Uno");
        Escribir(repo, "a.txt", "++ 600 000 000\n");
        var segundo = Commit(repo, "Dos");

        Assert.Equal([Aviso, $"{segundo}:a.txt:1 · teléfono · 6** *** *00", "1 posibles datos personales.", Consola.FinHistorial], Historial(repo));
    }

    [Fact]
    public void Historial_UnRetornoDeCarroSuelto_NoParteLaLinea()
    {
        var repo = Repo();
        Escribir(repo, "a.txt", "uno\r dos\n600 000 000\n");
        var primero = Commit(repo, "Uno");

        Assert.Equal([Aviso, $"{primero}:a.txt:2 · teléfono · 6** *** *00", "1 posibles datos personales.", Consola.FinHistorial], Historial(repo));
    }

    [Fact]
    public void Historial_LoQueSoloAnadeUnaFusion_TambienSale()
    {
        var repo = Repo();
        Escribir(repo, "a.txt", "base\n");
        Commit(repo, "Base");
        Git(repo, "checkout", "-q", "-b", "rama");
        Escribir(repo, "a.txt", "rama\n");
        Commit(repo, "Rama");
        Git(repo, "checkout", "-q", "-");
        Escribir(repo, "a.txt", "principal\n");
        Commit(repo, "Principal");
        Git(repo, "merge", "-q", "--no-commit", "-s", "ours", "rama");
        Escribir(repo, "a.txt", "principal\n600 000 000\n");
        var fusion = Commit(repo, "Fusión");

        Assert.Equal([Aviso, $"{fusion}:a.txt:2 · teléfono · 6** *** *00", "1 posibles datos personales.", Consola.FinHistorial], Historial(repo));
    }

    [Fact]
    public void Historial_LasRutasTambienSeRevisanYSeTapan()
    {
        var repo = Repo();
        Escribir(repo, "datos/600 000 000.txt", "nada\n");
        var primero = Commit(repo, "Uno");

        Assert.Equal([Aviso, $"{primero}:datos/6** *** *00.txt:(nombre) · teléfono · 6** *** *00", "1 posibles datos personales.", Consola.FinHistorial],
            Historial(repo));
    }
}
