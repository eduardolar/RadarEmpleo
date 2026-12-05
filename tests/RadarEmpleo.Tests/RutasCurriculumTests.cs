using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Tests;

/// <summary>Las rutas de la Curriculum: la app nunca vuelve a crear la raíz. Todo en una carpeta temporal.</summary>
public sealed class RutasCurriculumTests : IDisposable
{
    private readonly string _raiz = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"radar-rutas-{Guid.NewGuid():N}")).FullName;

    /// <summary>La app solo crea subcarpetas de la Curriculum si ya existe: nunca vuelve a crear la raíz.</summary>
    [Fact]
    public void LaAppNoVuelveACrearLaCurriculum()
    {
        var rutas = new RutasCurriculum(Path.Combine(_raiz, "Curriculum"));

        var error = Assert.Throws<DirectoryNotFoundException>(() => rutas.CrearSubcarpeta(rutas.CarpetaRadar!));

        Assert.Equal(RutasCurriculum.MensajeSinCarpeta, error.Message);
        Assert.False(Directory.Exists(rutas.Carpeta));
        Directory.CreateDirectory(rutas.Carpeta!);
        rutas.CrearSubcarpeta(rutas.CarpetaRadar!);
        Assert.True(Directory.Exists(rutas.CarpetaRadar));
    }

    public void Dispose()
    {
        try { Directory.Delete(_raiz, recursive: true); } catch (IOException) { /* temporal: ya lo limpiará el sistema */ }
    }
}
