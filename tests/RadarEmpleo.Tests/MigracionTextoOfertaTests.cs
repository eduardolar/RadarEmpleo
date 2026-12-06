using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>
/// Migración <c>TextoOferta</c> con <see cref="MigracionConCopia"/> sobre una BD «de antes» en un archivo temporal: deja
/// la copia, no toca ninguna candidatura (todas quedan sin texto pegado) y la columna nueva se puede guardar y leer.
/// Datos inventados.
/// </summary>
public sealed class MigracionTextoOfertaTests : IDisposable
{
    private const string MigracionAnterior = "20261204145726_Envios";
    // Las 19:00 UTC de diciembre son las 20:00 en Madrid.
    private static readonly DateTime Ahora = new(2026, 12, 4, 19, 0, 0, DateTimeKind.Utc);

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-tests-textooferta-{Guid.NewGuid():N}");
    private readonly string _ruta;

    public MigracionTextoOfertaTests()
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

    [Fact]
    public async Task Migrar_DejaLaCopiaYLasCandidaturasDeAntesSinTextoPegado()
    {
        using (var db = Contexto())
        {
            db.GetService<IMigrator>().Migrate(MigracionAnterior);
            db.Database.ExecuteSqlRaw("""
                INSERT INTO "Empresas" ("Id", "Nombre", "NombreNormalizado") VALUES (1, 'Acme', 'acme');
                INSERT INTO "Candidaturas" ("Id", "EmpresaId", "Puesto", "Enlace", "Modalidad", "Encaje", "Pega", "Analisis", "Estado", "FechaDeteccion", "FechaEstado", "FechaUltimoCambio", "Origen") VALUES
                    (7, 1, 'Desarrollador .NET', 'https://www.linkedin.com/jobs/view/1000000001', 'Remoto', 'Alto', 'Inglés', '- Encaja.', 'Detectada', '2026-11-09 09:00:00', '2026-11-09 09:00:00', '2026-11-09 09:00:00', 'Manual');
                """);
        }

        string? copia;
        using (var db = Contexto())
            copia = MigracionConCopia.Migrar(db, _ruta, Ahora);

        Assert.Equal(_ruta + ".antes-de-20261204200000.bak", copia);
        Assert.True(File.Exists(copia));
        await using (var db = Contexto())
        {
            var candidatura = await db.Candidaturas.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal((7, "Desarrollador .NET", "https://www.linkedin.com/jobs/view/1000000001", "Inglés", "- Encaja.", (string?)null),
                (candidatura.Id, candidatura.Puesto, candidatura.Enlace, candidatura.Pega, candidatura.Analisis, candidatura.TextoOferta));
            Assert.Equal(new DateTime(2026, 11, 9, 9, 0, 0, DateTimeKind.Utc), candidatura.FechaUltimoCambio);

            var texto = new string('a', Candidatura.LargoTextoOferta);
            await db.Candidaturas.Where(c => c.Id == 7).ExecuteUpdateAsync(s => s.SetProperty(c => c.TextoOferta, texto), cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(texto, await db.Candidaturas.Select(c => c.TextoOferta).SingleAsync(cancellationToken: TestContext.Current.CancellationToken));
        }
    }
}
