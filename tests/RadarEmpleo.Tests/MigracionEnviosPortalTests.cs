using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>
/// Migración <c>EnviosPortal</c> con <see cref="MigracionConCopia"/> sobre una BD con envíos por correo de la F9 en un
/// archivo temporal: deja la copia, no toca ningún envío y el índice de «uno que ocupa por candidatura» pasa a contar
/// también los estados de los portales (un LoTerminasTu impide otro; uno Cancelado, no). Datos inventados.
/// </summary>
public sealed class MigracionEnviosPortalTests : IDisposable
{
    private const string MigracionAnterior = "20261204203312_TextoOferta";
    // Las 09:00 UTC de diciembre son las 10:00 en Madrid.
    private static readonly DateTime Ahora = new(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc);
    private const string Cuenta = "ana@hotmail.example";
    private const string Enlace = "https://www.linkedin.com/jobs/view/1000000001";
    private static readonly AdjuntoEnvio Cv = new(20, "CV_Acme.pdf", 120_000, new string('a', 64));

    private const string IndiceAntes =
        """CREATE UNIQUE INDEX "IX_Envios_CandidaturaId_Ocupa" ON "Envios" ("CandidaturaId") WHERE "Estado" IN ('Rellenando', 'EsperaTuOk', 'Enviando', 'Enviada', 'SinConfirmar')""";
    private const string IndiceDespues =
        """CREATE UNIQUE INDEX "IX_Envios_CandidaturaId_Ocupa" ON "Envios" ("CandidaturaId") WHERE "Estado" IN ('Comprobando', 'Rellenando', 'EsperaTuOk', 'Enviando', 'Enviada', 'NecesitaTuAyuda', 'LoTerminasTu', 'SinConfirmar')""";

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-tests-enviosportal-{Guid.NewGuid():N}");
    private readonly string _ruta;
    private readonly List<(int Id, int CandidaturaId, EstadoEnvio Estado, string Hash)> _enviosAntes = [];
    private readonly string? _copia;

    public MigracionEnviosPortalTests()
    {
        Directory.CreateDirectory(_carpeta);
        _ruta = Path.Combine(_carpeta, "radar.db");

        using (var db = Contexto())
        {
            db.GetService<IMigrator>().Migrate(MigracionAnterior);
            db.Database.ExecuteSqlRaw("""
                INSERT INTO "Empresas" ("Id", "Nombre", "NombreNormalizado") VALUES (1, 'Acme', 'acme');
                INSERT INTO "Candidaturas" ("Id", "EmpresaId", "Puesto", "Enlace", "Modalidad", "Encaje", "Estado", "FechaDeteccion", "FechaEstado", "FechaUltimoCambio", "Origen") VALUES
                    (7, 1, 'Desarrollador .NET', NULL, 'Remoto', 'Alto', 'Enviada', '2026-11-09 09:00:00', '2026-12-04 09:00:00', '2026-12-04 09:00:00', 'Manual'),
                    (8, 1, 'Programador', NULL, 'Remoto', 'Medio', 'Preparada', '2026-11-09 09:00:00', '2026-12-03 09:00:00', '2026-12-03 09:00:00', 'Manual'),
                    (9, 1, 'Backend', 'https://www.linkedin.com/jobs/view/1000000001', 'Remoto', 'Alto', 'Preparada', '2026-11-09 09:00:00', '2026-12-03 09:00:00', '2026-12-03 09:00:00', 'Manual');
                INSERT INTO "Preparaciones" ("Id", "CandidaturaId", "Estado", "Paso", "Vuelta", "CorreccionesExtra", "CvPartidaRuta", "Stack", "ConCarta", "CanalPrevisto", "DestinoCorreo", "CarpetaSemana", "Veredicto", "InformeRevisorJson", "FallosDeReglas", "CambiosJson", "PuentesJson", "DudasJson", "AceptadaPorEduardo", "CosteUsd", "FechaAlta", "Inicio", "FechaEstado", "Fin", "Error", "EstadoAlFallar") VALUES
                    (5, 7, 'Lista', 2, 0, 0, 'CVs/CV_Ejemplo_NET.docx', 'NET', 0, NULL, NULL, 'Semana 2026-11-30 (30 nov - 6 dic)', 'Lista', NULL, 0, NULL, NULL, NULL, 0, '0.8', '2026-12-03 08:00:00', '2026-12-03 08:00:01', '2026-12-03 08:20:00', '2026-12-03 08:20:00', NULL, NULL),
                    (6, 8, 'Lista', 2, 0, 0, 'CVs/CV_Ejemplo_NET.docx', 'NET', 0, NULL, NULL, 'Semana 2026-11-30 (30 nov - 6 dic)', 'Lista', NULL, 0, NULL, NULL, NULL, 0, '0.8', '2026-12-03 08:00:00', '2026-12-03 08:00:01', '2026-12-03 08:20:00', '2026-12-03 08:20:00', NULL, NULL),
                    (10, 9, 'Lista', 2, 0, 0, 'CVs/CV_Ejemplo_NET.docx', 'NET', 0, NULL, NULL, 'Semana 2026-11-30 (30 nov - 6 dic)', 'Lista', NULL, 0, NULL, NULL, NULL, 0, '0.8', '2026-12-03 08:00:00', '2026-12-03 08:00:01', '2026-12-03 08:20:00', '2026-12-03 08:20:00', NULL, NULL);
                """);

            // Los de la F9: uno enviado y otro descartado de la 7, un borrador de la 8 y uno que no salió de la 9.
            var enviado = Correo(7, 5);
            enviado.EmpezarEnvio(Cuenta, Ahora.AddDays(-1));
            enviado.MarcarEnviada(Ahora.AddDays(-1));
            var descartado = Correo(7, 5);
            descartado.Cancelar(Ahora.AddDays(-2));
            var fallido = Correo(9, 10);
            fallido.EmpezarEnvio(Cuenta, Ahora.AddDays(-1));
            fallido.DejarSinConfirmar("Sin respuesta", Ahora.AddDays(-1));
            fallido.ConfirmarQueNoSalio(Ahora.AddDays(-1));
            db.Envios.AddRange(descartado, enviado, Correo(8, 6), fallido);
            db.SaveChanges();
            _enviosAntes.AddRange(db.Envios.AsNoTracking().OrderBy(e => e.Id).AsEnumerable()
                .Select(e => (e.Id, e.CandidaturaId, e.Estado, e.HashResumen)));
            Assert.Equal(IndiceAntes, IndiceQueOcupa(db));
        }

        using (var db = Contexto())
            _copia = MigracionConCopia.Migrar(db, _ruta, Ahora);
    }

    public void Dispose()
    {
        try { Directory.Delete(_carpeta, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* temporal: ya lo limpiará el barrido */ }
    }

    private AppDbContext Contexto() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(new SqliteConnectionStringBuilder { DataSource = _ruta, Pooling = false }.ToString()).Options);

    private static Envio Correo(int candidaturaId, int preparacionId) =>
        Envio.Nuevo(candidaturaId, preparacionId, Cuenta, "rrhh@acme.example", "Candidatura", "Hola:\nAdjunto mi CV.", [Cv], Ahora.AddDays(-3));

    private static Envio Portal(int candidaturaId = 9, int preparacionId = 10) =>
        Envio.NuevoPorPortal(candidaturaId, preparacionId, CanalEnvio.LinkedIn, Enlace, [Cv], Ahora);

    private static string IndiceQueOcupa(AppDbContext db) =>
        db.Database.SqlQueryRaw<string>(
            $"""SELECT "sql" AS "Value" FROM sqlite_master WHERE type = 'index' AND name = '{AppDbContext.IndiceEnvioQueOcupa}'""").Single();

    private async Task<int> GuardarAsync(Envio envio)
    {
        await using var db = Contexto();
        db.Envios.Add(envio);
        await db.SaveChangesAsync();
        return envio.Id;
    }

    [Fact]
    public async Task Migrar_DejaLaCopia_NoTocaLosEnviosDeLaF9_YAmpliaElIndice()
    {
        Assert.Equal(_ruta + ".antes-de-20261205100000.bak", _copia);
        Assert.True(File.Exists(_copia));

        await using var db = Contexto();
        var despues = (await db.Envios.AsNoTracking().OrderBy(e => e.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken))
            .Select(e => (e.Id, e.CandidaturaId, e.Estado, e.HashResumen)).ToList();
        Assert.Equal(_enviosAntes, despues);
        Assert.Equal([EstadoEnvio.Cancelada, EstadoEnvio.Enviada, EstadoEnvio.EsperaTuOk, EstadoEnvio.Fallido], despues.Select(e => e.Estado));
        Assert.All(await db.Envios.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken), e => Assert.Equal(CanalEnvio.Correo, e.Canal));
        Assert.Equal(IndiceDespues, IndiceQueOcupa(db));
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task UnaSolicitudPorElPortalPendiente_ImpideOtra_YDescartadaDejaPrepararOtra()
    {
        // La 9 solo tenía un correo que no salió: entra la solicitud por el portal.
        var primera = await GuardarAsync(Portal());

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => GuardarAsync(Portal()));
        Assert.True(ErroresSqlite.EsViolacionUnica(error, out _));
        await Assert.ThrowsAsync<DbUpdateException>(() => GuardarAsync(Correo(9, 10)));

        await using (var db = Contexto())
        {
            (await db.Envios.SingleAsync(e => e.Id == primera, cancellationToken: TestContext.Current.CancellationToken)).Cancelar(Ahora.AddMinutes(1));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        var segunda = await GuardarAsync(Portal());

        await using var lectura = Contexto();
        Assert.Equal([(primera, EstadoEnvio.Cancelada), (segunda, EstadoEnvio.LoTerminasTu)],
            (await lectura.Envios.Where(e => e.CandidaturaId == 9 && e.Canal == CanalEnvio.LinkedIn).OrderBy(e => e.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken))
                .Select(e => (e.Id, e.Estado)));
    }

    [Fact]
    public async Task ConUnCorreoDeLaF9QueOcupa_NoEntraUnaSolicitudPorElPortal()
    {
        await Assert.ThrowsAsync<DbUpdateException>(() => GuardarAsync(Portal(candidaturaId: 8, preparacionId: 6)));
        await Assert.ThrowsAsync<DbUpdateException>(() => GuardarAsync(Portal(candidaturaId: 7, preparacionId: 5)));

        await using var db = Contexto();
        Assert.Equal(_enviosAntes.Select(e => e.Id), await db.Envios.OrderBy(e => e.Id).Select(e => e.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UnaSolicitudPorElPortal_SeGuardaYSeLeeEntera_ConLosEnumsComoTexto()
    {
        var envio = Portal();
        envio.YaLaHeEnviado("Solicitud enviada a Acme", Ahora.AddMinutes(30));
        var id = await GuardarAsync(envio);

        await using var db = Contexto();
        var leido = await db.Envios.AsNoTracking().SingleAsync(e => e.Id == id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((CanalEnvio.LinkedIn, ModoEnvio.Manual, EstadoEnvio.Enviada), (leido.Canal, leido.Modo, leido.Estado));
        Assert.Equal((Enlace, "", "", ""), (leido.Destino, leido.Asunto, leido.Cuerpo, leido.CuentaRemitente));
        Assert.Equal([Cv], leido.LeerAdjuntos());
        Assert.Equal((envio.HashResumen, envio.HashResumen), (leido.HashResumen, leido.CalcularResumen([Cv])));
        Assert.Equal(("Solicitud enviada a Acme", (DateTime?)Ahora.AddMinutes(30)), (leido.TextoConfirmacion, leido.FechaEnvio));
        Assert.Equal("LinkedIn Manual Enviada",
            await db.Database.SqlQuery<string>(
                $"""SELECT "Canal" || ' ' || "Modo" || ' ' || "Estado" AS "Value" FROM "Envios" WHERE "Id" = {id}""").SingleAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DeshacerLaMigracion_DejaElIndiceDeLaF9_ConLosEnviosComoEstaban()
    {
        await using var db = Contexto();
        db.GetService<IMigrator>().Migrate(MigracionAnterior);

        Assert.Equal(IndiceAntes, IndiceQueOcupa(db));
        Assert.Equal(_enviosAntes, (await db.Envios.AsNoTracking().OrderBy(e => e.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken))
            .Select(e => (e.Id, e.CandidaturaId, e.Estado, e.HashResumen)).ToList());
    }
}
