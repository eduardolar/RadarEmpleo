namespace RadarEmpleo.Tests;

/// <summary>El barrido de la carpeta temporal, sobre una carpeta propia y con fechas falsas.</summary>
public sealed class BarridoTemporalesTests : IDisposable
{
    private static readonly DateTime Ahora = new(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Viejo = Ahora.AddHours(-25);
    private static readonly DateTime Reciente = Ahora.AddHours(-23);

    private readonly string _raiz = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"barrido-prueba-{Guid.NewGuid():N}")).FullName;

    public void Dispose()
    {
        try { Directory.Delete(_raiz, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* temporal */ }
    }

    private string Archivo(string nombre, DateTime fecha)
    {
        var ruta = Path.Combine(_raiz, nombre);
        File.WriteAllText(ruta, "x");
        File.SetLastWriteTimeUtc(ruta, fecha);
        return ruta;
    }

    private string Carpeta(string nombre, DateTime fecha)
    {
        var ruta = Directory.CreateDirectory(Path.Combine(_raiz, nombre)).FullName;
        File.WriteAllText(Path.Combine(ruta, "dentro.md"), "x");
        Directory.SetLastWriteTimeUtc(ruta, fecha);
        return ruta;
    }

    private string[] Quedan() =>
        Directory.EnumerateFileSystemEntries(_raiz).Select(e => Path.GetFileName(e)).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void Barrer_SoloBorraLoDeLosTestsConMasDeUnDia()
    {
        Archivo("radar-tests-viejo.db", Viejo);
        Archivo("radar-tests-viejo.db-wal", Viejo);
        Carpeta("radar-tests-datos-viejo", Viejo);
        Carpeta("radar-cola-vieja", Viejo);
        Archivo("radar-cola-vieja.txt", Viejo);
        // Recientes: pueden ser de otra ejecución en marcha.
        Archivo("radar-tests-reciente.db", Reciente);
        Carpeta("radar-cola-reciente", Reciente);
        // Viejos pero de otros: worktrees, artefactos, la sonda, mayúsculas distintas.
        Carpeta("radar-wt", Viejo);
        Carpeta("ltmp-art", Viejo);
        Carpeta("radar-sonda-vieja", Viejo);
        Archivo("Radar-Tests-mayusculas.db", Viejo);
        Archivo("otro-radar-tests-x.db", Viejo);

        var borrados = BarridoTemporales.Barrer(_raiz, Ahora - BarridoTemporales.Antiguedad);

        Assert.Equal(5, borrados);
        Assert.Equal(
            ["Radar-Tests-mayusculas.db", "ltmp-art", "otro-radar-tests-x.db", "radar-cola-reciente", "radar-sonda-vieja",
                "radar-tests-reciente.db", "radar-wt"],
            Quedan());
        // Lo de dentro de las carpetas que se quedan, intacto.
        Assert.True(File.Exists(Path.Combine(_raiz, "radar-wt", "dentro.md")));
        Assert.True(File.Exists(Path.Combine(_raiz, "radar-cola-reciente", "dentro.md")));
    }

    [Fact]
    public void Barrer_CarpetaQueNoExiste_NoFallaYNoBorraNada()
    {
        Assert.Equal(0, BarridoTemporales.Barrer(Path.Combine(_raiz, "no-existe"), Ahora));
        Assert.Empty(Quedan());
    }

    [FactSoloWindows("solo Windows impide borrar un archivo abierto")]
    public void Barrer_LoBloqueado_SeDejaYSigueConLoDemas()
    {
        var bloqueada = Carpeta("radar-tests-bloqueada", Viejo);
        Archivo("radar-tests-suelto.db", Viejo);
        var abierto = Archivo("radar-tests-abierto.db", Viejo);
        using (new FileStream(Path.Combine(bloqueada, "dentro.md"), FileMode.Open, FileAccess.Read, FileShare.None))
        using (new FileStream(abierto, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Directory.SetLastWriteTimeUtc(bloqueada, Viejo);
            Assert.Equal(1, BarridoTemporales.Barrer(_raiz, Ahora - BarridoTemporales.Antiguedad));
        }

        Assert.Equal(["radar-tests-abierto.db", "radar-tests-bloqueada"], Quedan());
        Assert.True(File.Exists(Path.Combine(bloqueada, "dentro.md")));
    }
}
