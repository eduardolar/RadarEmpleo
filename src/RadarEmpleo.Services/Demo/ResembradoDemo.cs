using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace RadarEmpleo.Services.Demo;

/// <summary>
/// En la demo, vuelve a sembrar cada <see cref="Intervalo"/>: lo que haya cambiado un visitante vuelve a los datos de
/// ejemplo. La primera siembra la hace la API al arrancar. Solo se registra en Demo, y el sembrador además se niega en Local.
/// Un fallo se apunta en el log y se vuelve a intentar a la hora siguiente; si solo falla el radar, la demo sí se ha
/// resembrado y el log lo dice así.
/// </summary>
public sealed class ResembradoDemo(SembradorDemo sembrador, ILogger<ResembradoDemo> registro) : BackgroundService
{
    public static readonly TimeSpan Intervalo = TimeSpan.FromHours(1);

    public const string MensajeSembrada = "La demo se ha vuelto a sembrar.";
    public const string MensajeSembradaSinRadar = "La demo se ha vuelto a sembrar, pero no se ha podido escribir su radar: se vuelve a intentar a la hora siguiente.";
    public const string MensajeFallo = "No se ha podido volver a sembrar la demo ({Fallo}).";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var temporizador = new PeriodicTimer(Intervalo);
        try
        {
            while (await temporizador.WaitForNextTickAsync(stoppingToken)) await ResembrarAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // La API se cierra.
        }
    }

    /// <summary>Una vuelta: siembra y lo apunta en el log. Solo lanza si se está cerrando la API.</summary>
    internal async Task ResembrarAsync(CancellationToken stoppingToken)
    {
        try
        {
            if (await sembrador.SembrarAsync(stoppingToken)) registro.LogInformation(MensajeSembrada);
            else registro.LogWarning(MensajeSembradaSinRadar);
        }
        // Solo la parada de la API corta el bucle: cualquier otro fallo, también una cancelación de dentro, espera a
        // la hora siguiente.
        catch (Exception error) when (!stoppingToken.IsCancellationRequested)
        {
            registro.LogError(MensajeFallo, DatosEnLog.Fallo(error));
        }
    }
}
