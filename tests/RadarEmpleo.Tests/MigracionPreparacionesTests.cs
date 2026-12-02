using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>
/// Migración <c>Preparaciones</c> sobre una BD con documentos y ejecuciones «de antes»: las claves foráneas nuevas
/// reconstruyen las dos tablas y no se puede perder ninguna fila. También el índice de una sola preparación activa por
/// candidatura y lo que pasa al borrar. Datos inventados.
/// </summary>
public sealed class MigracionPreparacionesTests : IDisposable
{
    private const string MigracionAnterior = "20261129231027_MotivoApartadaOferta";
    private static readonly DateTime Ahora = new(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;

    public MigracionPreparacionesTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;

        using (var db = new AppDbContext(_options))
            db.GetService<IMigrator>().Migrate(MigracionAnterior);

        Ejecutar("""
            INSERT INTO "Empresas" ("Id", "Nombre", "NombreNormalizado") VALUES (1, 'Acme', 'acme');
            INSERT INTO "Candidaturas" ("Id", "EmpresaId", "Puesto", "Modalidad", "Encaje", "Estado", "FechaDeteccion", "FechaEstado", "FechaUltimoCambio", "Origen") VALUES
                (7, 1, 'Desarrollador .NET', 'Remoto', 'Alto', 'Detectada', '2026-11-09 09:00:00', '2026-11-09 09:00:00', '2026-11-09 09:00:00', 'Manual'),
                (8, 1, 'Programador', 'Remoto', 'Medio', 'Detectada', '2026-11-09 09:00:00', '2026-11-09 09:00:00', '2026-11-09 09:00:00', 'Manual');

            INSERT INTO "Documentos" ("Id", "CandidaturaId", "Tipo", "NombreArchivo", "RutaRelativa", "Encontrado", "Origen", "PreparacionId", "Vigente", "HashSha256", "Paginas", "FechaAlta") VALUES
                (20, 7, 'CV', 'CV_Acme.pdf', 'Candidaturas/S/CV_Acme.pdf', 1, 'Manual', NULL, 1, 'abc', NULL, '2026-11-10 10:00:00'),
                (21, 7, 'CV', 'CV_Acme_viejo.pdf', 'Candidaturas/S/CV_Acme_viejo.pdf', 0, 'Manual', 5, 0, NULL, 1, '2026-11-09 10:00:00'),
                (22, 7, 'Carta', 'Carta_Acme.pdf', 'Candidaturas/S/Carta_Acme.pdf', 1, 'Registro', NULL, 1, NULL, NULL, '2026-11-10 10:00:00');

            INSERT INTO "EjecucionesAgente" ("Id", "Tarea", "ParametrosJson", "Estado", "FechaAlta", "PresupuestoUsd", "TiempoMaximoSegundos", "CancelacionPedida", "CandidaturaId", "PreparacionId", "Paso", "CosteUsd", "Resumen") VALUES
                (30, 'AnalizarEncaje', '{"candidaturaId":7}', 'Ok', '2026-11-16 08:00:00', '0.50', 300, 0, 7, NULL, NULL, '0.1834', 'Encaje alto.'),
                (31, 'Rastreo', '{}', 'Error', '2026-11-17 08:00:00', '3.0', 1800, 0, NULL, 5, 2, NULL, NULL);
            """);

        using (var db = new AppDbContext(_options))
            db.Database.Migrate();
    }

    public void Dispose() => _connection.Dispose();

    private void Ejecutar(string sql)
    {
        using var comando = _connection.CreateCommand();
        comando.CommandText = sql;
        comando.ExecuteNonQuery();
    }

    private static Preparacion Nueva(int candidaturaId = 7) =>
        Preparacion.Nueva(candidaturaId, "CVs/CV_Ejemplo_Persona_NET.docx", "NET", true, "Semana 2026-11-30 (30 nov - 6 dic)", Ahora);

    private async Task<int> GuardarAsync(Preparacion preparacion)
    {
        await using var db = new AppDbContext(_options);
        db.Preparaciones.Add(preparacion);
        await db.SaveChangesAsync();
        return preparacion.Id;
    }

    [Fact]
    public async Task Migrar_NoPierdeDocumentosNiEjecucionesYQuitaLasPreparacionesQueNoExistian()
    {
        await using var db = new AppDbContext(_options);

        var documentos = await db.Documentos.AsNoTracking().OrderBy(d => d.Id).ToListAsync();
        Assert.Equal([20, 21, 22], documentos.Select(d => d.Id));
        Assert.All(documentos, d => Assert.Null(d.PreparacionId));
        Assert.All(documentos, d => Assert.Equal(7, d.CandidaturaId));
        Assert.Equal([TipoDocumento.CV, TipoDocumento.CV, TipoDocumento.Carta], documentos.Select(d => d.Tipo));
        Assert.Equal([true, false, true], documentos.Select(d => d.Vigente));
        Assert.Equal([true, false, true], documentos.Select(d => d.Encontrado));
        Assert.Equal("Candidaturas/S/CV_Acme_viejo.pdf", documentos[1].RutaRelativa);
        Assert.Equal("CV_Acme.pdf", documentos[0].NombreArchivo);
        Assert.Equal("abc", documentos[0].HashSha256);
        Assert.Equal(1, documentos[1].Paginas);
        Assert.Equal(OrigenDocumento.Registro, documentos[2].Origen);
        Assert.Equal(new DateTime(2026, 11, 9, 10, 0, 0, DateTimeKind.Utc), documentos[1].FechaAlta);

        var ejecuciones = await db.EjecucionesAgente.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        Assert.Equal([30, 31], ejecuciones.Select(e => e.Id));
        Assert.All(ejecuciones, e => Assert.Null(e.PreparacionId));
        Assert.Equal([TareaAgente.AnalizarEncaje, TareaAgente.Rastreo], ejecuciones.Select(e => e.Tarea));
        Assert.Equal([EstadoEjecucion.Ok, EstadoEjecucion.Error], ejecuciones.Select(e => e.Estado));
        Assert.Equal(7, ejecuciones[0].CandidaturaId);
        Assert.Equal(0.1834m, ejecuciones[0].CosteUsd);
        Assert.Equal(0.50m, ejecuciones[0].PresupuestoUsd);
        Assert.Equal("Encaje alto.", ejecuciones[0].Resumen);
        Assert.Equal(2, ejecuciones[1].Paso);
        Assert.Equal(1800, ejecuciones[1].TiempoMaximoSegundos);

        Assert.Empty(await db.Preparaciones.ToListAsync());

        // Las claves foráneas siguen en pie después de reconstruir las tablas.
        using var comprobar = _connection.CreateCommand();
        comprobar.CommandText = "PRAGMA foreign_key_check;";
        using var lector = await comprobar.ExecuteReaderAsync();
        Assert.False(await lector.ReadAsync());
    }

    [Fact]
    public void Migrar_ConservaElIndiceDeUnDocumentoVigentePorTipo()
    {
        var error = Assert.Throws<SqliteException>(() => Ejecutar("""
            INSERT INTO "Documentos" ("CandidaturaId", "Tipo", "NombreArchivo", "RutaRelativa", "Encontrado", "Origen", "Vigente", "FechaAlta")
                VALUES (7, 'CV', 'x.pdf', 'otro.pdf', 1, 'Manual', 1, '2026-11-30 09:00:00');
            """));

        Assert.True(ErroresSqlite.EsViolacionUnica(error, out _));
    }

    [Fact]
    public void Migrar_CreaElIndiceParcialDeUnaPreparacionActiva()
    {
        using var comando = _connection.CreateCommand();
        comando.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = $nombre";
        comando.Parameters.AddWithValue("$nombre", AppDbContext.IndicePreparacionActiva);

        Assert.Equal(
            """CREATE UNIQUE INDEX "IX_Preparaciones_CandidaturaId_Activa" ON "Preparaciones" ("CandidaturaId") WHERE "Estado" IN ('EnCola', 'Redactando', 'Revisando', 'Corrigiendo')""",
            comando.ExecuteScalar() as string);
    }

    [Theory]
    [InlineData(EstadoPreparacion.EnCola)]
    [InlineData(EstadoPreparacion.Redactando)]
    [InlineData(EstadoPreparacion.Revisando)]
    [InlineData(EstadoPreparacion.Corrigiendo)]
    public async Task DosActivasDeLaMismaCandidatura_LaBdRechazaLaSegunda(EstadoPreparacion estadoDeLaPrimera)
    {
        var primera = Nueva();
        if (estadoDeLaPrimera != EstadoPreparacion.EnCola) primera.EmpezarRedaccion(Ahora);
        if (estadoDeLaPrimera == EstadoPreparacion.Revisando) primera.PasarARevision(Ahora, null, null, null);
        if (estadoDeLaPrimera == EstadoPreparacion.Corrigiendo) primera.AnotarFallos(Ahora, "{}");
        Assert.Equal(estadoDeLaPrimera, primera.Estado);
        var id = await GuardarAsync(primera);

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => GuardarAsync(Nueva()));

        Assert.True(ErroresSqlite.EsViolacionUnica(error, out _));
        await using var db = new AppDbContext(_options);
        Assert.Equal([id], await db.Preparaciones.Select(p => p.Id).ToListAsync());
        // La de otra candidatura sí entra.
        await GuardarAsync(Nueva(candidaturaId: 8));
    }

    [Fact]
    public async Task LasTerminadasNoCuentan_PeroReactivarUnaConOtraActivaLaBdLoRechaza()
    {
        var lista = Nueva();
        lista.EmpezarRedaccion(Ahora);
        lista.PasarARevision(Ahora, null, null, null);
        lista.Aprobar(Ahora, null);
        var fallida = Nueva();
        fallida.EmpezarRedaccion(Ahora);
        fallida.Fallar(Ahora, "Se acabó el tiempo.");
        var cancelada = Nueva();
        cancelada.Cancelar(Ahora);
        await GuardarAsync(lista);
        var idFallida = await GuardarAsync(fallida);
        await GuardarAsync(cancelada);
        await GuardarAsync(Nueva());

        await using (var db = new AppDbContext(_options))
        {
            Assert.Equal(4, await db.Preparaciones.CountAsync());
            var reintentada = await db.Preparaciones.SingleAsync(p => p.Id == idFallida);
            reintentada.Reintentar(Ahora);
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.True(ErroresSqlite.EsViolacionUnica(error, out _));
        }

        await using var lectura = new AppDbContext(_options);
        Assert.Equal(EstadoPreparacion.Error, (await lectura.Preparaciones.AsNoTracking().SingleAsync(p => p.Id == idFallida)).Estado);
    }

    [Fact]
    public async Task UnaPreparacion_SeGuardaYSeLeeEntera()
    {
        var preparacion = Nueva();
        preparacion.EmpezarRedaccion(Ahora.AddMinutes(1));
        preparacion.PasarARevision(Ahora.AddMinutes(2), """["c"]""", """["p"]""", """["d"]""");
        preparacion.AnotarFallos(Ahora.AddMinutes(3), """{"fallos":[]}""");
        preparacion.SumarCoste(1.2345m);
        preparacion.Fallar(Ahora.AddMinutes(4), "Cierra el CV en Word y pulsa Reintentar.");
        var id = await GuardarAsync(preparacion);

        await using var db = new AppDbContext(_options);
        var leida = await db.Preparaciones.AsNoTracking().SingleAsync(p => p.Id == id);

        Assert.Equal(7, leida.CandidaturaId);
        Assert.Equal(EstadoPreparacion.Error, leida.Estado);
        Assert.Equal(EstadoPreparacion.Corrigiendo, leida.EstadoAlFallar);
        Assert.Equal((3, 1, 0), (leida.Paso, leida.Vuelta, leida.CorreccionesExtra));
        Assert.Equal("CVs/CV_Ejemplo_Persona_NET.docx", leida.CvPartidaRuta);
        Assert.Equal("NET", leida.Stack);
        Assert.True(leida.ConCarta);
        Assert.Equal("Semana 2026-11-30 (30 nov - 6 dic)", leida.CarpetaSemana);
        Assert.Null(leida.CanalPrevisto);
        Assert.Null(leida.DestinoCorreo);
        Assert.Equal(VeredictoRevision.Corregir, leida.Veredicto);
        Assert.Equal("""{"fallos":[]}""", leida.InformeRevisorJson);
        Assert.Equal(("""["c"]""", """["p"]""", """["d"]"""), (leida.CambiosJson, leida.PuentesJson, leida.DudasJson));
        Assert.False(leida.AceptadaPorEduardo);
        Assert.Equal(1.2345m, leida.CosteUsd);
        Assert.Equal("Cierra el CV en Word y pulsa Reintentar.", leida.Error);
        Assert.Equal(Ahora, leida.FechaAlta);
        Assert.Equal(Ahora.AddMinutes(1), leida.Inicio);
        Assert.Equal(Ahora.AddMinutes(4), leida.FechaEstado);
        Assert.Equal(Ahora.AddMinutes(4), leida.Fin);
        Assert.Equal(DateTimeKind.Utc, leida.Fin!.Value.Kind);

        // Los enums van como texto.
        using var comando = _connection.CreateCommand();
        comando.CommandText = """SELECT "Estado" || ' ' || "Veredicto" || ' ' || "EstadoAlFallar" FROM "Preparaciones" """;
        Assert.Equal("Error Corregir Corrigiendo", comando.ExecuteScalar() as string);
    }

    [Fact]
    public async Task BorrarLaPreparacion_DejaSusDocumentosYEjecucionesSinElla()
    {
        var id = await GuardarAsync(Nueva());
        await using (var db = new AppDbContext(_options))
        {
            (await db.Documentos.SingleAsync(d => d.Id == 20)).PreparacionId = id;
            var ejecucion = EjecucionAgente.Nueva(TareaAgente.Redactar, "{}", 1m, 480, null, Ahora, 7);
            ejecucion.PreparacionId = id;
            ejecucion.Paso = 1;
            db.EjecucionesAgente.Add(ejecucion);
            await db.SaveChangesAsync();
        }

        await using (var db = new AppDbContext(_options))
        {
            var conDocumentos = await db.Preparaciones.AsNoTracking().Include(p => p.Documentos).SingleAsync(p => p.Id == id);
            Assert.Equal([20], conDocumentos.Documentos.Select(d => d.Id));
            await db.Preparaciones.Where(p => p.Id == id).ExecuteDeleteAsync();
        }

        await using var lectura = new AppDbContext(_options);
        Assert.Null((await lectura.Documentos.AsNoTracking().SingleAsync(d => d.Id == 20)).PreparacionId);
        Assert.Equal(3, await lectura.Documentos.CountAsync());
        var ejecucionDespues = await lectura.EjecucionesAgente.AsNoTracking().SingleAsync(e => e.Tarea == TareaAgente.Redactar);
        Assert.Null(ejecucionDespues.PreparacionId);
        Assert.Equal(1, ejecucionDespues.Paso);
    }

    [Fact]
    public async Task UnDocumentoOUnaEjecucionDeUnaPreparacionQueNoExiste_LaBdLoRechaza()
    {
        await using var db = new AppDbContext(_options);
        (await db.Documentos.SingleAsync(d => d.Id == 20)).PreparacionId = 99;
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        await using var otra = new AppDbContext(_options);
        (await otra.EjecucionesAgente.SingleAsync(e => e.Id == 30)).PreparacionId = 99;
        await Assert.ThrowsAsync<DbUpdateException>(() => otra.SaveChangesAsync());

        await using var lectura = new AppDbContext(_options);
        Assert.Null((await lectura.Documentos.AsNoTracking().SingleAsync(d => d.Id == 20)).PreparacionId);
        Assert.Null((await lectura.EjecucionesAgente.AsNoTracking().SingleAsync(e => e.Id == 30)).PreparacionId);
    }

    [Fact]
    public async Task BorrarLaCandidatura_BorraSusPreparaciones()
    {
        await GuardarAsync(Nueva());
        var deOtra = await GuardarAsync(Nueva(candidaturaId: 8));

        await using (var db = new AppDbContext(_options))
            await db.Candidaturas.Where(c => c.Id == 7).ExecuteDeleteAsync();

        await using var lectura = new AppDbContext(_options);
        Assert.Equal([deOtra], await lectura.Preparaciones.Select(p => p.Id).ToListAsync());
    }
}
