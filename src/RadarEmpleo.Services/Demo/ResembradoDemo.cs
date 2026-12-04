using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace RadarEmpleo.Services.Demo;

/// <summary>
/// En la demo, vuelve a sembrar cada <see cref="Intervalo"/>: lo que haya cambiado un visitante vuelve a los datos de
/// ejemplo. La primera siembra la hace la API al arrancar. Solo se registra en Demo, y el sembrador además se niega en Local.
/// Un fallo se apunta en el log y se vuelve a intentar a la hora siguiente.
/// </summary>
public sealed class ResembradoDemo(SembradorDemo sembrador, ILogger<ResembradoDemo> registro) : BackgroundService
{
    public static readonly TimeSpan Intervalo = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var temporizador = new PeriodicTimer(Intervalo);
        try
        {
            while (await temporizador.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await sembrador.SembrarAsync(stoppingToken);
                    registro.LogInformation("La demo se ha vuelto a sembrar.");
                }
                // Solo la parada de la API corta el bucle: cualquier otro fallo, también una cancelación de dentro, espera a
                // la hora siguiente.
                catch (Exception error) when (!stoppingToken.IsCancellationRequested)
                {
                    registro.LogError("No se ha podido volver a sembrar la demo ({Fallo}).", DatosEnLog.Fallo(error));
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // La API se cierra.
        }
    }
}
