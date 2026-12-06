using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RadarEmpleo.Data;

namespace RadarEmpleo.Tests;

/// <summary>
/// Migración <c>DispositivosMovil</c> sobre una BD «de antes» en un archivo temporal: no toca lo que había, crea la tabla
/// con el índice único del hash y, al deshacerla, la quita. Datos inventados.
/// </summary>
public sealed class MigracionDispositivosMovilTests : IDisposable
{
    private const string MigracionAnterior = "20261205105531_VolverARevisar";

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-tests-movil-{Guid.NewGuid():N}");
    private readonly string _ruta;

    public MigracionDispositivosMovilTests()
    {
        Directory.CreateDirectory(_carpeta);
        _ruta = Path.Combine(_carpeta, "radar.db");
    }

    public void Dispose()
    {
        try { Directory.Delete(_carpeta, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* temporal: ya lo limpiará el barrido */ }
    }

    private AppDbContext Contexto() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(new SqliteConnectionStringBuilder { DataSource = _ruta, Pooling = false }.ToString()).Options);

    private static string? Sql(AppDbContext db, string nombre) =>
        db.Database.SqlQueryRaw<string>("""SELECT "sql" AS "Value" FROM sqlite_master WHERE name = {0}""", nombre).AsEnumerable().SingleOrDefault();

    [Fact]
    public async Task Migrar_CreaLaTablaConElHashUnico_SinTocarLoDeAntes_YDeshacerlaLaQuita()
    {
        using (var db = Contexto())
        {
            db.GetService<IMigrator>().Migrate(MigracionAnterior);
            db.Database.ExecuteSqlRaw("""INSERT INTO "Empresas" ("Id", "Nombre", "NombreNormalizado") VALUES (1, 'Acme', 'acme');""");
        }

        await using (var db = Contexto())
        {
            await db.Database.MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal("""CREATE UNIQUE INDEX "IX_DispositivosMovil_HashToken" ON "DispositivosMovil" ("HashToken")""",
                Sql(db, "IX_DispositivosMovil_HashToken"));
            Assert.Equal(["Acme"], await db.Empresas.Select(e => e.Nombre).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));

            const string alta = """INSERT INTO "DispositivosMovil" ("Nombre", "HashToken", "FechaAlta") VALUES ('Móvil', 'abc', '2026-12-05 10:00:00')""";
            await db.Database.ExecuteSqlRawAsync(alta, cancellationToken: TestContext.Current.CancellationToken);
            var duplicado = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(alta, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(19, duplicado.SqliteErrorCode);
        }

        using (var db = Contexto())
        {
            db.GetService<IMigrator>().Migrate(MigracionAnterior);
            Assert.Null(Sql(db, "DispositivosMovil"));
            Assert.Equal(["Acme"], db.Empresas.Select(e => e.Nombre).ToList());
        }
    }
}
