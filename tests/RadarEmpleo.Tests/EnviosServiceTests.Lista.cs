using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Tests;

/// <summary><see cref="RadarEmpleo.Services.EnviosService.ListarTodosAsync"/>: la lista de <c>GET /api/envios</c>.</summary>
public sealed partial class EnviosServiceTests
{
    /// <summary>
    /// Siembra, el 25/10/2026 (cambio de hora de octubre), uno a las 23:59 de Madrid (22:59Z) y otro a las 00:00 del 26
    /// (23:00Z), más uno Cancelado del 27.
    /// </summary>
    private async Task<(int Dia25, int Dia26, int Cancelado)> SembrarListaAsync()
    {
        await using var db = CreateContext();
        return (await EnviosDePrueba.SembrarAsync(db, "Uno Ejemplo", EstadoEnvio.EsperaTuOk, new DateTime(2026, 10, 25, 22, 59, 0, DateTimeKind.Utc)),
            await EnviosDePrueba.SembrarAsync(db, "Dos Ejemplo", EstadoEnvio.LoTerminasTu, new DateTime(2026, 10, 25, 23, 0, 0, DateTimeKind.Utc),
                CanalEnvio.InfoJobs, "Fullstack"),
            await EnviosDePrueba.SembrarAsync(db, "Tres Ejemplo", EstadoEnvio.Cancelada, AhoraInicial));
    }

    [Fact]
    public async Task ListarTodos_SinFiltros_TodosDelUltimoEnCambiarAlPrimero_SoloConElResumen()
    {
        var (dia25, dia26, cancelado) = await SembrarListaAsync();

        var lista = await Servicio().ListarTodosAsync(null, null, TestContext.Current.CancellationToken);

        Assert.Equal([cancelado, dia26, dia25], lista.Select(e => e.Id));
        Assert.Equal(new EnvioResumenDto(dia26, lista[1].CandidaturaId, "Dos Ejemplo", "Fullstack", CanalEnvio.InfoJobs, EstadoEnvio.LoTerminasTu,
            new DateTime(2026, 10, 25, 23, 0, 0, DateTimeKind.Utc)), lista[1]);
    }

    [Fact]
    public async Task ListarTodos_DesdeUnDia_EsDesdeLaMedianocheDeMadrid_ConElCambioDeHora()
    {
        var (_, dia26, cancelado) = await SembrarListaAsync();

        var lista = await Servicio().ListarTodosAsync(new DateTime(2026, 10, 26), null, TestContext.Current.CancellationToken);

        Assert.Equal([cancelado, dia26], lista.Select(e => e.Id));
    }

    [Fact]
    public async Task ListarTodos_PorEstado_SoloLosDeEse_YConDesde_LosDosFiltros()
    {
        var (dia25, _, _) = await SembrarListaAsync();

        Assert.Equal([dia25], (await Servicio().ListarTodosAsync(null, EstadoEnvio.EsperaTuOk, TestContext.Current.CancellationToken)).Select(e => e.Id));
        Assert.Empty(await Servicio().ListarTodosAsync(new DateTime(2026, 10, 26), EstadoEnvio.EsperaTuOk, TestContext.Current.CancellationToken));
        Assert.Empty(await Servicio().ListarTodosAsync(null, EstadoEnvio.Enviada, TestContext.Current.CancellationToken));
    }
}
