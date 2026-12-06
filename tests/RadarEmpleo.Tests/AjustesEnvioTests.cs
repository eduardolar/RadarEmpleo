using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary><see cref="AjustesEnvio"/> (F11): activar, apagar, pausar, los fallos seguidos y el límite diario, sin BD.</summary>
public class AjustesEnvioTests
{
    private static readonly DateTime Ahora = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Luego = Ahora.AddHours(2);

    private static AjustesEnvio Activos()
    {
        var a = new AjustesEnvio();
        a.Activar(Ahora);
        return a;
    }

    [Fact]
    public void Nuevos_NacenApagadosConLosValoresPorDefecto()
    {
        var a = new AjustesEnvio();

        Assert.Equal(1, a.Id);
        Assert.False(a.Activo);
        Assert.Null(a.ActivadoEn);
        Assert.False(a.PrimeroConfirmado);
        Assert.Equal(3, a.LimiteDiario);
        Assert.False(a.Pausado);
        Assert.Null(a.MotivoPausa);
        Assert.Null(a.PausadoEn);
        Assert.Equal(0, a.FallosSeguidos);
        Assert.Equal(0, a.Version);
        Assert.False(a.EnMarcha);
        Assert.Equal((10, 9, 21), (AjustesEnvio.MinutosEntreEnvios, AjustesEnvio.HoraDesde, AjustesEnvio.HoraHasta));
    }

    [Fact]
    public void Activar_LoEnciendeYElPrimeroEsperaElOk()
    {
        var a = Activos();

        Assert.True(a.Activo);
        Assert.True(a.EnMarcha);
        Assert.Equal(Ahora, a.ActivadoEn);
        Assert.False(a.PrimeroConfirmado);
        Assert.Equal(1, a.Version);
    }

    [Fact]
    public void Activar_YaActivo_NoEsUnaActivacionNueva()
    {
        var a = Activos();
        a.ConfirmarPrimero();

        a.Activar(Luego);

        Assert.Equal(Ahora, a.ActivadoEn);
        Assert.True(a.PrimeroConfirmado);
        Assert.Equal(2, a.Version);
    }

    [Fact]
    public void ApagarYVolverAActivar_ElPrimeroVuelveAEsperarElOk()
    {
        var a = Activos();
        a.ConfirmarPrimero();
        a.Pausar("Prueba", Ahora);

        a.Desactivar();
        Assert.False(a.Activo);
        Assert.Null(a.ActivadoEn);
        Assert.False(a.Pausado);
        Assert.Null(a.MotivoPausa);

        a.Activar(Luego);
        Assert.True(a.EnMarcha);
        Assert.Equal(Luego, a.ActivadoEn);
        Assert.False(a.PrimeroConfirmado);
    }

    [Fact]
    public void Desactivar_Apagado_NoCambiaNada()
    {
        var a = new AjustesEnvio();

        a.Desactivar();

        Assert.Equal(0, a.Version);
    }

    [Fact]
    public void Pausar_GuardaElMotivoYLaHora_YNoEstaEnMarcha()
    {
        var a = Activos();

        Assert.True(a.Pausar(AjustesEnvio.MotivoPausaManual, Luego));

        Assert.True(a.Pausado);
        Assert.False(a.EnMarcha);
        Assert.Equal("Lo has pausado tú.", a.MotivoPausa);
        Assert.Equal(Luego, a.PausadoEn);
        Assert.Equal(2, a.Version);
    }

    [Fact]
    public void Pausar_YaEnPausa_SeQuedaElPrimerMotivo()
    {
        var a = Activos();
        a.Pausar(AjustesEnvio.MotivoPausaSinConfirmar, Ahora);

        Assert.False(a.Pausar(AjustesEnvio.MotivoPausaManual, Luego));

        Assert.Equal(AjustesEnvio.MotivoPausaSinConfirmar, a.MotivoPausa);
        Assert.Equal(Ahora, a.PausadoEn);
        Assert.Equal(2, a.Version);
    }

    [Fact]
    public void Pausar_Apagado_NoHaceNada()
    {
        var a = new AjustesEnvio();

        Assert.False(a.Pausar(AjustesEnvio.MotivoPausaManual, Ahora));

        Assert.False(a.Pausado);
        Assert.Null(a.MotivoPausa);
        Assert.Equal(0, a.Version);
    }

    [Fact]
    public void Pausar_MotivoLargo_SeRecortaA500()
    {
        var a = Activos();

        a.Pausar("  " + new string('x', 600) + "  ", Ahora);

        Assert.Equal(new string('x', 500), a.MotivoPausa);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Pausar_SinMotivo_Lanza(string motivo)
    {
        var a = Activos();

        Assert.Throws<ArgumentException>(() => a.Pausar(motivo, Ahora));
        Assert.False(a.Pausado);
    }

    [Fact]
    public void Reanudar_QuitaLaPausaYLosFallos()
    {
        var a = Activos();
        a.AnotarFallo(Ahora);
        a.AnotarFallo(Ahora);
        Assert.True(a.Pausado);

        Assert.True(a.Reanudar());

        Assert.True(a.EnMarcha);
        Assert.Null(a.MotivoPausa);
        Assert.Null(a.PausadoEn);
        Assert.Equal(0, a.FallosSeguidos);
    }

    [Fact]
    public void Reanudar_SinPausa_NoCambiaNada()
    {
        var a = Activos();

        Assert.False(a.Reanudar());

        Assert.Equal(1, a.Version);
    }

    [Fact]
    public void AnotarFallo_UnoNoPausa_DosSeguidosSi()
    {
        var a = Activos();

        Assert.False(a.AnotarFallo(Ahora));
        Assert.Equal(1, a.FallosSeguidos);
        Assert.False(a.Pausado);

        Assert.True(a.AnotarFallo(Luego));
        Assert.Equal(2, a.FallosSeguidos);
        Assert.True(a.Pausado);
        Assert.Equal("Outlook ha rechazado dos envíos seguidos.", a.MotivoPausa);
        Assert.Equal(Luego, a.PausadoEn);
    }

    [Fact]
    public void AnotarExito_EntreDosFallos_NoPausa()
    {
        var a = Activos();

        a.AnotarFallo(Ahora);
        a.AnotarExito();
        Assert.Equal(0, a.FallosSeguidos);
        a.AnotarFallo(Luego);

        Assert.Equal(1, a.FallosSeguidos);
        Assert.False(a.Pausado);
    }

    [Fact]
    public void ConfirmarPrimero_SoloConElAutomaticoActivo()
    {
        var apagado = new AjustesEnvio();
        apagado.ConfirmarPrimero();
        Assert.False(apagado.PrimeroConfirmado);

        var a = Activos();
        a.ConfirmarPrimero();
        Assert.True(a.PrimeroConfirmado);
        Assert.Equal(2, a.Version);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(5)]
    public void CambiarLimite_De1A5_Vale(int limite)
    {
        var a = new AjustesEnvio();

        a.CambiarLimite(limite);

        Assert.Equal(limite, a.LimiteDiario);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(-1)]
    public void CambiarLimite_Fuera_LanzaYNoCambiaNada(int limite)
    {
        var a = new AjustesEnvio();

        var ex = Assert.Throws<ValidacionException>(() => a.CambiarLimite(limite));

        Assert.Equal("El límite diario tiene que estar entre 1 y 5 envíos.", ex.Message);
        Assert.Equal("limiteDiario", ex.Campo);
        Assert.Equal(3, a.LimiteDiario);
        Assert.Equal(0, a.Version);
    }

    [Fact]
    public void CambiarLimite_ElMismo_NoSubeLaVersion()
    {
        var a = new AjustesEnvio();

        a.CambiarLimite(3);

        Assert.Equal(0, a.Version);
    }
}
