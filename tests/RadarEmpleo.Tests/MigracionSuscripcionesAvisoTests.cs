using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Movil;

namespace RadarEmpleo.Tests;

/// <summary>
/// Migración <c>SuscripcionesAviso</c> aplicada de verdad (el disparador no lo crea <c>EnsureCreated</c>) sobre una BD
/// temporal: deja los móviles de antes como estaban, la suscripción se borra al desvincular el móvil (venga de donde venga el
/// cambio) y al borrarlo, y al deshacerla se quitan la tabla y el disparador. Datos inventados.
/// </summary>
public sealed class MigracionSuscripcionesAvisoTests : IDisposable
{
    private const string MigracionAnterior = "20261205105916_DispositivosMovil";
    private const string Disparador = "TR_DispositivosMovil_Desvincular_BorraAvisos";

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-tests-avisos-{Guid.NewGuid():N}");
    private readonly string _ruta;
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public MigracionSuscripcionesAvisoTests()
    {
        Directory.CreateDirectory(_carpeta);
        _ruta = Path.Combine(_carpeta, "radar.db");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_carpeta, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* temporal: ya lo limpiará el barrido */ }
    }

    private DbContextOptions<AppDbContext> Opciones() =>
        new DbContextOptionsBuilder<AppDbContext>().UseSqlite(new SqliteConnectionStringBuilder { DataSource = _ruta, Pooling = false }.ToString()).Options;

    private AppDbContext Contexto() => new(Opciones());

    private static string? Sql(AppDbContext db, string nombre) =>
        db.Database.SqlQueryRaw<string>("""SELECT "sql" AS "Value" FROM sqlite_master WHERE name = {0}""", nombre).AsEnumerable().SingleOrDefault();

    private static async Task SuscribirAsync(AppDbContext db, int movil, CancellationToken ct)
    {
        db.SuscripcionesAviso.Add(new SuscripcionAviso
        {
            DispositivoMovilId = movil, Endpoint = $"https://fcm.googleapis.com/fcm/send/{movil}", P256dh = ReglasAvisosTests.P256dh,
            Auth = ReglasAvisosTests.Auth, FechaAlta = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc)
        });
        await db.SaveChangesAsync(ct);
    }

    [Fact]
    public async Task AlDesvincularOBorrarElMovil_SuSuscripcionSeBorra_YDeshacerlaQuitaTablaYDisparador()
    {
        using (var db = Contexto())
        {
            db.GetService<IMigrator>().Migrate(MigracionAnterior);
            db.Database.ExecuteSqlRaw("""
                INSERT INTO "DispositivosMovil" ("Id", "Nombre", "HashToken", "FechaAlta") VALUES
                (1, 'Móvil de Ana', 'h1', '2026-12-05 10:00:00'), (2, 'Tableta de Ana', 'h2', '2026-12-05 10:00:00'),
                (3, 'Móvil viejo', 'h3', '2026-12-05 10:00:00');
                """);
        }

        await using (var db = Contexto())
        {
            await db.Database.MigrateAsync(_ct);
            Assert.Equal("""CREATE UNIQUE INDEX "IX_SuscripcionesAviso_DispositivoMovilId" ON "SuscripcionesAviso" ("DispositivoMovilId")""",
                Sql(db, "IX_SuscripcionesAviso_DispositivoMovilId"));
            Assert.Equal(["Móvil de Ana", "Tableta de Ana", "Móvil viejo"],
                await db.DispositivosMovil.OrderBy(d => d.Id).Select(d => d.Nombre).ToListAsync(_ct));
            foreach (var movil in new[] { 1, 2, 3 }) await SuscribirAsync(db, movil, _ct);
        }

        // «Desvincular» desde el PC: con la escritura del propio servicio, sin que sepa nada de los avisos.
        var reloj = new RelojFijo(new DateTime(2026, 12, 6, 11, 0, 0, DateTimeKind.Utc));
        var dispositivos = new DispositivosMovilService(new TestDbContextFactory(Opciones()), reloj,
            Microsoft.Extensions.Options.Options.Create(new OpcionesMovil()), NullLogger<DispositivosMovilService>.Instance);
        Assert.True(await dispositivos.DesvincularAsync(1));

        await using (var db = Contexto())
        {
            Assert.Equal([2, 3], await db.SuscripcionesAviso.OrderBy(s => s.DispositivoMovilId).Select(s => s.DispositivoMovilId).ToListAsync(_ct));
            // Otro cambio del móvil (su último uso) no la toca; borrarlo, sí.
            await db.Database.ExecuteSqlRawAsync("""UPDATE "DispositivosMovil" SET "UltimoUso" = '2026-12-06 11:00:00' WHERE "Id" = 2""", _ct);
            await db.Database.ExecuteSqlRawAsync("""DELETE FROM "DispositivosMovil" WHERE "Id" = 3""", _ct);
            Assert.Equal([2], await db.SuscripcionesAviso.Select(s => s.DispositivoMovilId).ToListAsync(_ct));
        }

        using (var db = Contexto())
        {
            db.GetService<IMigrator>().Migrate(MigracionAnterior);
            Assert.Null(Sql(db, "SuscripcionesAviso"));
            Assert.Null(Sql(db, Disparador));
            Assert.Equal(["Móvil de Ana", "Tableta de Ana"], db.DispositivosMovil.OrderBy(d => d.Id).Select(d => d.Nombre).ToList());
        }
    }
}
