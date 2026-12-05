using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RadarEmpleo.Data;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="MigracionConCopia"/> sobre una BD en un archivo temporal: copia la de antes solo si hay migraciones
/// pendientes, no deja archivos abiertos y, si no puede copiar, no migra. Datos inventados.
/// </summary>
public sealed class MigracionConCopiaTests : IDisposable
{
    private const string MigracionAnterior = "20261129231027_MotivoApartadaOferta";
    // Las 19:00 UTC de diciembre son las 20:00 en Madrid.
    private static readonly DateTime Ahora = new(2026, 12, 2, 19, 0, 0, DateTimeKind.Utc);

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-tests-copia-{Guid.NewGuid():N}");
    private readonly string _ruta;

    public MigracionConCopiaTests()
    {
        Directory.CreateDirectory(_carpeta);
        _ruta = Path.Combine(_carpeta, "radar.db");
    }

    public void Dispose()
    {
        try { Directory.Delete(_carpeta, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* temporal: ya lo limpiará el barrido */ }
    }

    private string Copia => _ruta + ".antes-de-20261202200000.bak";

    // Sin agrupar conexiones: al cerrar el contexto el archivo queda libre, y así se ve si la copia deja algo abierto.
    private static string Cadena(string ruta) => new SqliteConnectionStringBuilder { DataSource = ruta, Pooling = false }.ToString();

    private AppDbContext Contexto() => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(Cadena(_ruta)).Options);

    private static T Consultar<T>(string ruta, string sql)
    {
        using var conexion = new SqliteConnection(Cadena(ruta));
        conexion.Open();
        using var comando = conexion.CreateCommand();
        comando.CommandText = sql;
        return (T)Convert.ChangeType(comando.ExecuteScalar()!, typeof(T));
    }

    private static bool TieneTabla(string ruta, string tabla) =>
        Consultar<long>(ruta, $"SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '{tabla}'") == 1;

    /// <summary>Una BD «de antes» (sin la tabla Preparaciones) con una empresa.</summary>
    private void CrearBdAnterior()
    {
        using var db = Contexto();
        db.GetService<IMigrator>().Migrate(MigracionAnterior);
        db.Database.ExecuteSqlRaw("""INSERT INTO "Empresas" ("Id", "Nombre", "NombreNormalizado") VALUES (1, 'Acme', 'acme');""");
    }

    private static void ExigirCerrado(string ruta)
    {
        using var exclusivo = new FileStream(ruta, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    private string[] Archivos() => Directory.GetFiles(_carpeta).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray()!;

    [Fact]
    public void SiLaBdNoExiste_LaCreaSinCopia()
    {
        string? copia;
        using (var db = Contexto())
            copia = MigracionConCopia.Migrar(db, _ruta, Ahora);

        Assert.Null(copia);
        Assert.True(TieneTabla(_ruta, "Preparaciones"));
        Assert.DoesNotContain(Archivos(), a => a.EndsWith(".bak", StringComparison.Ordinal));
    }

    [Fact]
    public void SiLaBdEstaAlDia_NoCopiaNada()
    {
        using (var db = Contexto())
            db.Database.Migrate();

        string? copia;
        using (var db = Contexto())
            copia = MigracionConCopia.Migrar(db, _ruta, Ahora);

        Assert.Null(copia);
        Assert.DoesNotContain(Archivos(), a => a.EndsWith(".bak", StringComparison.Ordinal));
    }

    [Fact]
    public void ConMigracionesPendientes_CopiaLaDeAntesYLuegoMigra_SinDejarNadaAbierto()
    {
        CrearBdAnterior();

        string? copia;
        using (var db = Contexto())
            copia = MigracionConCopia.Migrar(db, _ruta, Ahora);

        Assert.Equal(Copia, copia);
        // La copia es la BD de antes, con sus datos; la original está migrada y los conserva.
        Assert.False(TieneTabla(Copia, "Preparaciones"));
        Assert.Equal("Acme", Consultar<string>(Copia, """SELECT "Nombre" FROM "Empresas" WHERE "Id" = 1"""));
        Assert.Equal(MigracionAnterior,
            Consultar<string>(Copia, """SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1"""));
        Assert.Equal("ok", Consultar<string>(Copia, "PRAGMA integrity_check"));
        Assert.True(TieneTabla(_ruta, "Preparaciones"));
        Assert.Equal("Acme", Consultar<string>(_ruta, """SELECT "Nombre" FROM "Empresas" WHERE "Id" = 1"""));
        using (var db = Contexto())
            Assert.Empty(db.Database.GetPendingMigrations());

        ExigirCerrado(Copia);
        ExigirCerrado(_ruta);
        Assert.Single(Archivos(), a => a.EndsWith(".bak", StringComparison.Ordinal));
    }

    [Fact]
    public void LaCopiaLlevaTambienLoQueSigueEnElWal()
    {
        CrearBdAnterior();
        // Otra conexión abierta mientras se escribe: lo escrito se queda en el -wal, sin pasar al archivo principal.
        using (var abierta = new SqliteConnection(Cadena(_ruta)))
        {
            abierta.Open();
            using (var leer = abierta.CreateCommand())
            {
                leer.CommandText = "SELECT COUNT(*) FROM \"Empresas\"";
                Assert.Equal(1L, leer.ExecuteScalar());
            }
            Assert.Equal("wal", Consultar<string>(_ruta, "PRAGMA journal_mode"));
            using (var db = Contexto())
                db.Database.ExecuteSqlRaw("""INSERT INTO "Empresas" ("Id", "Nombre", "NombreNormalizado") VALUES (2, 'Otra', 'otra');""");
            Assert.True(new FileInfo(_ruta + "-wal").Length > 0);

            using (var db = Contexto())
                MigracionConCopia.Migrar(db, _ruta, Ahora);
        }

        Assert.Equal(2, Consultar<long>(Copia, """SELECT COUNT(*) FROM "Empresas" """));
        Assert.Equal("Otra", Consultar<string>(Copia, """SELECT "Nombre" FROM "Empresas" WHERE "Id" = 2"""));
        Assert.Equal(2, Consultar<long>(_ruta, """SELECT COUNT(*) FROM "Empresas" """));
    }

    [Fact]
    public void SiNoPuedeCopiar_NoMigraYNoTocaLaCopiaQueYaHabia()
    {
        CrearBdAnterior();
        File.WriteAllText(Copia, "la copia de un intento anterior");

        using (var db = Contexto())
        {
            var error = Assert.Throws<InvalidOperationException>(() => MigracionConCopia.Migrar(db, _ruta, Ahora));
            Assert.Equal($"No se ha podido copiar la base de datos a «{Copia}» antes de actualizarla. No se ha tocado.", error.Message);
            Assert.IsType<IOException>(error.InnerException);
        }

        Assert.False(TieneTabla(_ruta, "Preparaciones"));
        Assert.Equal(MigracionAnterior,
            Consultar<string>(_ruta, """SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1"""));
        Assert.Equal("Acme", Consultar<string>(_ruta, """SELECT "Nombre" FROM "Empresas" WHERE "Id" = 1"""));
        Assert.Equal("la copia de un intento anterior", File.ReadAllText(Copia));
        ExigirCerrado(_ruta);
    }

    [Fact]
    public void SiElDestinoNoSePuedeCrear_NoMigra()
    {
        CrearBdAnterior();
        // Una carpeta con el nombre de la copia: SQLite no puede crear ahí el archivo.
        Directory.CreateDirectory(Copia);

        using (var db = Contexto())
        {
            var error = Assert.Throws<InvalidOperationException>(() => MigracionConCopia.Migrar(db, _ruta, Ahora));
            Assert.IsType<SqliteException>(error.InnerException);
        }

        Assert.False(TieneTabla(_ruta, "Preparaciones"));
        Assert.True(Directory.Exists(Copia));
        Assert.DoesNotContain(Archivos(), a => a.EndsWith(".bak", StringComparison.Ordinal));
        ExigirCerrado(_ruta);
    }

    [Theory]
    [InlineData("2026-07-01T10:05:09Z", "20260701120509")]
    [InlineData("2026-12-31T23:30:00Z", "20270101003000")]
    public void RutaCopia_LlevaLaHoraDeMadrid(string utc, string sello)
    {
        var ahora = DateTime.Parse(utc, null, System.Globalization.DateTimeStyles.AdjustToUniversal);

        Assert.Equal($"radar.db.antes-de-{sello}.bak", MigracionConCopia.RutaCopia("radar.db", ahora));
    }
}
