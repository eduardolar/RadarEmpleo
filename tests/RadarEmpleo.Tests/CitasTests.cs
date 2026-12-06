using RadarEmpleo.Services.Agentes;

namespace RadarEmpleo.Tests;

/// <summary><see cref="Citas"/>: cómo se busca una cita en su fuente. Datos inventados.</summary>
public sealed class CitasTests
{
    private const string Fuente = "Persona Ejemplo\nDesarrolladora  .NET con 3 años en C#.\n1.º de DAM…";

    [Theory]
    [InlineData("Desarrolladora .NET con 3 años")]
    [InlineData("  .NET   con 3 años en C#. ")]
    [InlineData("Persona Ejemplo Desarrolladora")]
    [InlineData("1.º de DAM…")]
    [InlineData("Persona\u200B Ejemplo")]
    [InlineData("ＮＥＴ con ３ años")]
    public void EstaLaCita_ComoSeEnsenaEnElPrompt(string cita) => Assert.True(Citas.Esta(cita, Fuente));

    [Theory]
    [InlineData("Desarrolladora .NET con 5 años")]
    [InlineData("desarrolladora .net")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void NoEsta_SiCambiaAlgoOEstaVacia(string? cita) => Assert.False(Citas.Esta(cita, Fuente));

    [Fact]
    public void SinFuente_NoEsta() => Assert.False(Citas.Esta("Persona", null));

    [Fact]
    public void Comparable_EsLaDeSalidaRevisar()
    {
        Assert.Equal("1.º de DAM…", Citas.Comparable("  1.º  de DAM… "));
        Assert.Equal(SalidaRevisar.Comparable(Fuente), Citas.Comparable(Fuente));
    }
}
