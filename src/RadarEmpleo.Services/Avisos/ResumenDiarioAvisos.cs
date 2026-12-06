using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace RadarEmpleo.Services.Avisos;

/// <summary>
/// Mira cada <see cref="Intervalo"/>, empezando al arrancar, si toca el resumen del día (<see cref="AvisosService.EnviarResumenSiTocaAsync"/>):
/// así sale a las 9:00 o, si el PC estaba apagado, al encenderlo. La hora la da <see cref="IClock"/>. Un fallo no lo para.
/// Solo en Local: en la demo no se construye.
/// </summary>
public sealed class ResumenDiarioAvisos(AvisosService avisos, ILogger<ResumenDiarioAvisos> log) : BackgroundService
{
    public static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var temporizador = new PeriodicTimer(Intervalo);
        do
        {
            try
            {
                await avisos.EnviarResumenSiTocaAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning("No se ha podido mandar el resumen del día ({Fallo}).", DatosEnLog.Fallo(e));
            }
        }
        while (await temporizador.WaitForNextTickAsync(stoppingToken));
    }
}
