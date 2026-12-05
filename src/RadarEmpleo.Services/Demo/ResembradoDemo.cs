using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Data;

namespace RadarEmpleo.Services.Demo;

/// <summary>
/// En la demo, vuelve a sembrar cada <see cref="Intervalo"/>: lo que haya cambiado un visitante vuelve a los datos de
/// ejemplo. La primera siembra la hace la API al arrancar. Solo se registra en Demo, y el sembrador además se niega en Local.
/// Un fallo se apunta en el log y se vuelve a intentar a la hora siguiente; si solo falla el radar, la demo sí se ha
/// resembrado y el log lo dice así. Después de sembrar compacta la BD (<see cref="CompactarAsync"/>), para que el archivo no
/// se quede con el tamaño de lo que llenó un visitante.
/// </summary>
/// <param name="factory">La BD que se compacta; sin ella (algunos tests del sembrador), no se compacta.</param>
public sealed class ResembradoDemo(SembradorDemo sembrador, ILogger<ResembradoDemo> registro, IDbContextFactory<AppDbContext>? factory = null)
    : BackgroundService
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

    /// <summary>Una vuelta: siembra, lo apunta en el log y compacta. Solo lanza si se está cerrando la API.</summary>
    internal async Task ResembrarAsync(CancellationToken stoppingToken)
    {
        try
        {
            if (await sembrador.SembrarAsync(stoppingToken)) registro.LogInformation(MensajeSembrada);
            else registro.LogWarning(MensajeSembradaSinRadar);
            if (factory is not null) await CompactarAsync(factory, registro, stoppingToken);
        }
        // Solo la parada de la API corta el bucle: cualquier otro fallo, también una cancelación de dentro, espera a
        // la hora siguiente.
        catch (Exception error) when (!stoppingToken.IsCancellationRequested)
        {
            registro.LogError(MensajeFallo, DatosEnLog.Fallo(error));
        }
    }

    /// <summary>
    /// <c>VACUUM</c>: vaciar la BD no encoge el archivo, así que sin esto se quedaría con lo que llenó un visitante. Va fuera
    /// de la transacción de la siembra (SQLite no lo admite dentro). La BD va en modo WAL: el checkpoint con TRUNCATE pasa lo
    /// compactado al archivo y deja el <c>-wal</c> vacío. Nunca lanza, salvo al cancelar: la siembra ya está hecha.
    /// </summary>
    public static async Task CompactarAsync(IDbContextFactory<AppDbContext> factory, ILogger registro, CancellationToken cancelacion = default)
    {
        try
        {
            await using var db = await factory.CreateDbContextAsync(cancelacion);
            await db.Database.ExecuteSqlRawAsync("VACUUM", cancelacion);
            await db.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE)", cancelacion);
        }
        catch (Exception error) when (!cancelacion.IsCancellationRequested)
        {
            registro.LogWarning("No se ha podido compactar la base de datos de la demo ({Fallo}).", DatosEnLog.Fallo(error));
        }
    }
}
