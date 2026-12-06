using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Tests;

/// <summary>Lo que la app apunta de sus escrituras en Curriculum (<see cref="EscriturasDeLaApp"/>). Solo en memoria.</summary>
public sealed class EscriturasDeLaAppTests
{
    private const string Ruta = "radar/envios.md";

    private readonly EscriturasDeLaApp _escrituras = new();

    private static string Hash(int i) => EscriturasDeLaApp.Hash(BitConverter.GetBytes(i));

    [Fact]
    public void ContieneDesde_CualquierApunteDespuesDeLaMarca_NoSoloElUltimo()
    {
        _escrituras.Apuntar(Ruta, Hash(0));
        var marca = _escrituras.Marca;
        _escrituras.Apuntar(Ruta, Hash(1));
        _escrituras.Apuntar(@"radar\envios.md", Hash(2).ToUpperInvariant());

        Assert.False(_escrituras.ContieneDesde(Ruta, Hash(0), marca));
        Assert.True(_escrituras.ContieneDesde(Ruta, Hash(1), marca));
        Assert.True(_escrituras.ContieneDesde(Ruta, Hash(2), marca));
        Assert.False(_escrituras.ContieneDesde("radar/candidaturas.md", Hash(1), 0));
        Assert.Equal(Hash(2), _escrituras.HashDesde(Ruta, marca));
        Assert.True(_escrituras.HayDesde(Ruta, marca));
        Assert.False(_escrituras.HayDesde(Ruta, _escrituras.Marca));
    }

    /// <summary>Por ruta solo se guardan los últimos <see cref="EscriturasDeLaApp.ApuntesPorRuta"/>: lo anterior se olvida.</summary>
    [Fact]
    public void Apuntar_MasDelTope_OlvidaLosMasAntiguosDeEsaRutaYNoLosDeOtra()
    {
        _escrituras.Apuntar("radar/candidaturas.md", Hash(-1));
        for (var i = 0; i <= EscriturasDeLaApp.ApuntesPorRuta; i++) _escrituras.Apuntar(Ruta, Hash(i));

        Assert.False(_escrituras.ContieneDesde(Ruta, Hash(0), 0));
        Assert.True(_escrituras.ContieneDesde(Ruta, Hash(1), 0));
        Assert.True(_escrituras.ContieneDesde(Ruta, Hash(EscriturasDeLaApp.ApuntesPorRuta), 0));
        Assert.True(_escrituras.ContieneDesde("radar/candidaturas.md", Hash(-1), 0));
    }
}
