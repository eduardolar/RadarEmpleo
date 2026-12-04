using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Demo;
using RadarEmpleo.Services.Ofertas;
using RadarEmpleo.Services.Pdf;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// La demo cerrada (F13, PR 4): los servicios que lanzan procesos o salen a internet se resuelven apagados y la cola de
/// Claude no existe. En Local no cambia nada. Ningún test lanza Claude, Word ni Graph.
/// </summary>
public sealed class DemoSeguridadApiTests
{
    [Fact]
    public void EnDemo_LosServiciosPeligrososSonLosApagados_YNoHayCola()
    {
        using var fabrica = new FabricaApi("Demo");
        var servicios = fabrica.Services;

        Assert.IsType<EjecutorClaudeApagado>(servicios.GetRequiredService<IEjecutorClaude>());
        Assert.IsType<ConversorPdfApagado>(servicios.GetRequiredService<IConversorPdf>());
        Assert.IsType<DescargadorOfertasApagado>(servicios.GetRequiredService<IDescargadorOfertas>());
        Assert.IsType<IdentidadCorreoApagada>(servicios.GetRequiredService<IIdentidadCorreo>());
        Assert.IsType<EnviadorCorreoApagado>(servicios.GetRequiredService<IEnviadorCorreo>());
        var cola = Assert.Single(servicios.GetServices<IHostedService>(), s => s is ConfiguracionDemo.SinCola or ProcesadorEjecuciones);
        Assert.IsType<ConfiguracionDemo.SinCola>(cola);

        // Y los servicios de la API se construyen con ellos: nada falla hasta que se les pide algo.
        using var ambito = servicios.CreateScope();
        Assert.NotNull(ambito.ServiceProvider.GetRequiredService<AgentesService>());
        Assert.NotNull(ambito.ServiceProvider.GetRequiredService<RadarEmpleo.Services.EnviosService>());
        Assert.Equal(EstadoConexionCorreo.SinConfigurar, servicios.GetRequiredService<IConexionCorreo>().Estado().Estado);
    }

    [Fact]
    public async Task LosApagados_LanzanSinHacerNada_ConUnMensajeClaro()
    {
        var sinCancelar = CancellationToken.None;

        await Apagado(Apagados.MensajeClaude, () => new EjecutorClaudeApagado().EjecutarAsync(null!, (_, _) => Assert.Fail("No debe empezar nada."), sinCancelar));
        await Apagado(Apagados.MensajeClaude, () => new EjecutorClaudeApagado().VersionAsync(sinCancelar));
        // Con rutas que existirían si se intentara: no se mira nada antes de lanzar.
        var docx = Path.Combine(Path.GetTempPath(), $"radar-demo-{Guid.NewGuid():N}.docx");
        var pdf = Path.ChangeExtension(docx, ".pdf");
        await Apagado(Apagados.MensajeWord, () => new ConversorPdfApagado().ConvertirAsync(docx, pdf, sinCancelar));
        Assert.False(File.Exists(pdf));
        await Apagado(Apagados.MensajeDescarga, () => new DescargadorOfertasApagado().DescargarAsync("https://empleo.ejemplo.es/a", TipoDescarga.Pagina, sinCancelar));
        await Apagado(Apagados.MensajeCorreo, () => new IdentidadCorreoApagada().ConectarAsync(_ => { Assert.Fail("No debe pedir código."); return Task.CompletedTask; }, sinCancelar));
        await Apagado(Apagados.MensajeCorreo, () => new IdentidadCorreoApagada().TokenSilenciosoAsync("cuenta", sinCancelar));
        await Apagado(Apagados.MensajeCorreo, () => new IdentidadCorreoApagada().QuitarAsync(sinCancelar));
        await Apagado(Apagados.MensajeEnvio, () => new EnviadorCorreoApagado().EnviarAsync(null!, "token", sinCancelar));
    }

    private static async Task Apagado(string mensaje, Func<Task> accion)
    {
        var error = await Assert.ThrowsAsync<ServicioApagadoException>(accion);
        Assert.Equal(mensaje, error.Message);
        Assert.IsAssignableFrom<InvalidOperationException>(error);
    }

    [Fact]
    public void EnLocal_LosServiciosSonLosDeSiempre_YLaColaExiste()
    {
        using var fabrica = new FabricaApi();
        var servicios = fabrica.Services;

        // FabricaApi pone en Local el ejecutor y el correo falsos.
        Assert.IsType<EjecutorClaudeFalso>(servicios.GetRequiredService<IEjecutorClaude>());
        Assert.IsType<ConversorPdfFalso>(servicios.GetRequiredService<IConversorPdf>());
        Assert.IsType<DescargadorOfertasFalso>(servicios.GetRequiredService<IDescargadorOfertas>());
        Assert.IsType<IdentidadCorreoFalsa>(servicios.GetRequiredService<IIdentidadCorreo>());
        Assert.IsType<EnviadorCorreoFalso>(servicios.GetRequiredService<IEnviadorCorreo>());
        Assert.Single(servicios.GetServices<IHostedService>().OfType<ProcesadorEjecuciones>());
        Assert.Empty(servicios.GetServices<IHostedService>().OfType<ConfiguracionDemo.SinCola>());
    }
}
