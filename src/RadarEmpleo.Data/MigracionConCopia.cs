using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Data;

/// <summary>
/// Aplica las migraciones pendientes al arrancar, dejando antes una copia de la base de datos al lado. Las migraciones de
/// SQLite que reconstruyen tablas no son atómicas: si se cortan a medias (un apagón, un error), la BD puede quedar sin
/// arrancar, y la copia es la forma de volver atrás.
/// </summary>
public static class MigracionConCopia
{
    /// <summary>
    /// Si la BD ya existe y le faltan migraciones, la copia a <c>&lt;ruta&gt;.antes-de-&lt;AAAAMMDDHHmmss&gt;.bak</c> (hora
    /// de Madrid) y después migra. Si no existe, la crea; si está al día, no hace nada. La copia se hace con la copia en
    /// línea de SQLite (incluye lo que todavía esté en el <c>-wal</c>) y con conexiones propias que se cierran al acabar:
    /// no deja ningún archivo abierto.
    /// </summary>
    /// <param name="rutaBaseDatos">Ruta del archivo de la BD de <paramref name="db"/>.</param>
    /// <returns>La ruta de la copia, o null si no ha hecho falta copiar.</returns>
    /// <exception cref="InvalidOperationException">No se ha podido copiar: no se ha migrado nada.</exception>
    public static string? Migrar(AppDbContext db, string rutaBaseDatos, DateTime ahoraUtc)
    {
        string? copia = null;
        if (File.Exists(rutaBaseDatos) && db.Database.GetPendingMigrations().Any())
        {
            copia = RutaCopia(rutaBaseDatos, ahoraUtc);
            try
            {
                Copiar(rutaBaseDatos, copia);
            }
            catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException(
                    $"No se ha podido copiar la base de datos a «{copia}» antes de actualizarla. No se ha tocado.", error);
            }
        }

        db.Database.Migrate();
        return copia;
    }

    /// <summary>Nombre de la copia: el de la BD más <c>.antes-de-AAAAMMDDHHmmss.bak</c>, con la hora de Madrid.</summary>
    public static string RutaCopia(string rutaBaseDatos, DateTime ahoraUtc) =>
        $"{rutaBaseDatos}.antes-de-{Fechas.UtcAMadrid(ahoraUtc).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}.bak";

    private static void Copiar(string origen, string destino)
    {
        // Nunca encima de otra copia (ni borrarla si esta falla): sería la de un intento anterior, justo la que hay que conservar.
        if (File.Exists(destino)) throw new IOException($"Ya existe «{destino}».");
        try
        {
            // Sin agrupar conexiones: al salir del using el archivo queda cerrado de verdad.
            using var desde = new SqliteConnection(Cadena(origen, SqliteOpenMode.ReadWrite));
            using var hasta = new SqliteConnection(Cadena(destino, SqliteOpenMode.ReadWriteCreate));
            desde.Open();
            hasta.Open();
            desde.BackupDatabase(hasta);
        }
        catch
        {
            // Una copia a medias no sirve y confunde.
            try { File.Delete(destino); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static string Cadena(string ruta, SqliteOpenMode modo) =>
        new SqliteConnectionStringBuilder { DataSource = ruta, Mode = modo, Pooling = false }.ToString();
}
