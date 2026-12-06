using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>
/// Migración <c>VolverARevisar</c> con <see cref="MigracionConCopia"/> sobre una BD «de antes» en un archivo temporal: deja
/// la copia, las preparaciones de antes quedan como estaban (sin revisión otra vez ni aviso) y las dos columnas nuevas se
/// guardan y se leen. Datos inventados.
/// </summary>
public sealed class MigracionVolverARevisarTests : IDisposable
{
    private const string MigracionAnterior = "20261205095840_EnviosPortal";
    // Las 10:00 UTC de diciembre son las 11:00 en Madrid.
    private static readonly DateTime Ahora = new(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-tests-volverarevisar-{Guid.NewGuid():N}");
    private readonly string _ruta;

    public MigracionVolverARevisarTests()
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
    public async Task Migrar_DejaLaCopiaYLasPreparacionesDeAntesSinRevisionOtraVez_YLasColumnasNuevasSeGuardan()
    {
        using (var db = Contexto())
        {
            db.GetService<IMigrator>().Migrate(MigracionAnterior);
            db.Database.ExecuteSqlRaw("""
                INSERT INTO "Empresas" ("Id", "Nombre", "NombreNormalizado") VALUES (1, 'Acme', 'acme');
                INSERT INTO "Candidaturas" ("Id", "EmpresaId", "Puesto", "Modalidad", "Encaje", "Estado", "FechaDeteccion", "FechaEstado", "FechaUltimoCambio", "Origen") VALUES
                    (7, 1, 'Desarrollador .NET', 'Remoto', 'Alto', 'Preparada', '2026-11-09 09:00:00', '2026-11-09 09:00:00', '2026-11-09 09:00:00', 'Manual');
                INSERT INTO "Preparaciones" ("Id", "CandidaturaId", "Estado", "Paso", "Vuelta", "CorreccionesExtra", "CvPartidaRuta", "Stack", "ConCarta", "CarpetaSemana", "Veredicto", "InformeRevisorJson", "FallosDeReglas", "AceptadaPorEduardo", "CosteUsd", "FechaAlta", "Inicio", "FechaEstado", "Fin") VALUES
                    (5, 7, 'Lista', 2, 0, 0, 'CVs/CV_Ejemplo_NET.docx', 'NET', 1, 'Semana 2026-11-30 (30 nov - 6 dic)', 'Lista', NULL, 0, 0, '1.5', '2026-12-03 08:00:00', '2026-12-03 08:00:01', '2026-12-03 08:20:00', '2026-12-03 08:20:00');
                """);
        }

        string? copia;
        using (var db = Contexto())
            copia = MigracionConCopia.Migrar(db, _ruta, Ahora);

        Assert.Equal(_ruta + ".antes-de-20261205110000.bak", copia);
        Assert.True(File.Exists(copia));
        await using (var db = Contexto())
        {
            var p = await db.Preparaciones.SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal((5, EstadoPreparacion.Lista, 2, 1.5m, (EstadoPreparacion?)null, (string?)null, true),
                (p.Id, p.Estado, p.Paso, p.CosteUsd, p.EstadoAntesDeRevisar, p.AvisoRevision, p.PuedeVolverARevisar));

            // Una revisión otra vez cancelada deja el aviso.
            p.VolverARevisar(Ahora);
            p.Cancelar(Ahora);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using (var db = Contexto())
        {
            var p = await db.Preparaciones.SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal((EstadoPreparacion.Lista, 3, (EstadoPreparacion?)null, Preparacion.MensajeRevisionCancelada),
                (p.Estado, p.Paso, p.EstadoAntesDeRevisar, p.AvisoRevision));

            // La siguiente guarda el estado al que volver.
            p.VolverARevisar(Ahora);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using (var db = Contexto())
        {
            var p = await db.Preparaciones.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal((EstadoPreparacion.Revisando, 4, (EstadoPreparacion?)EstadoPreparacion.Lista, (string?)null),
                (p.Estado, p.Paso, p.EstadoAntesDeRevisar, p.AvisoRevision));
        }
    }
}
