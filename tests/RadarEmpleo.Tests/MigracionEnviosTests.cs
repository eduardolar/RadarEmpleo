using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>
/// Migración <c>Envios</c> sobre una BD con candidaturas, preparaciones, documentos y ejecuciones «de antes»: solo crea la
/// tabla y no toca nada más. También el índice de un solo envío que ocupa por candidatura, la concurrencia y lo que pasa
/// al borrar. Datos inventados.
/// </summary>
public sealed class MigracionEnviosTests : IDisposable
{
    private const string MigracionAnterior = "20261202194340_Preparaciones";
    private static readonly DateTime Ahora = new(2026, 12, 4, 9, 0, 0, DateTimeKind.Utc);
    private const string Cuenta = "ana@hotmail.example";
    /// <summary>SQLITE_CONSTRAINT_FOREIGNKEY.</summary>
    private const int SqliteConstraintForeignKey = 787;
    private static readonly AdjuntoEnvio Cv = new(20, "CV_Acme.pdf", 120_000, new string('a', 64));
    private static readonly AdjuntoEnvio Carta = new(22, "Carta_Acme.pdf", 50_000, new string('b', 64));

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly Dictionary<string, string> _indicesAntes;
    private readonly Dictionary<string, long> _filasAntes;

    /// <summary>Las tablas que ya había: la migración no puede quitarles ni añadirles filas.</summary>
    private static readonly string[] TablasDeAntes =
        ["Empresas", "Candidaturas", "Preparaciones", "Documentos", "EjecucionesAgente", "CambiosEstado", "Notas", "Recordatorios"];

    public MigracionEnviosTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;

        using (var db = new AppDbContext(_options))
            db.GetService<IMigrator>().Migrate(MigracionAnterior);

        Ejecutar("""
            INSERT INTO "Empresas" ("Id", "Nombre", "NombreNormalizado") VALUES (1, 'Acme', 'acme');
            INSERT INTO "Candidaturas" ("Id", "EmpresaId", "Puesto", "Modalidad", "Encaje", "Estado", "FechaDeteccion", "FechaEstado", "FechaUltimoCambio", "Origen") VALUES
                (7, 1, 'Desarrollador .NET', 'Remoto', 'Alto', 'Preparada', '2026-11-09 09:00:00', '2026-12-03 09:00:00', '2026-12-03 09:00:00', 'Manual'),
                (8, 1, 'Programador', 'Remoto', 'Medio', 'Detectada', '2026-11-09 09:00:00', '2026-11-09 09:00:00', '2026-11-09 09:00:00', 'Manual');
            INSERT INTO "CambiosEstado" ("Id", "CandidaturaId", "De", "A", "Fecha", "Origen") VALUES
                (40, 7, 'Detectada', 'Preparada', '2026-12-03 09:00:00', 'Agente');
            INSERT INTO "Notas" ("Id", "CandidaturaId", "Texto", "Fecha", "Origen") VALUES
                (41, 7, 'CV y carta listos.', '2026-12-03 09:00:00', 'Agente');

            INSERT INTO "Preparaciones" ("Id", "CandidaturaId", "Estado", "Paso", "Vuelta", "CorreccionesExtra", "CvPartidaRuta", "Stack", "ConCarta", "CanalPrevisto", "DestinoCorreo", "CarpetaSemana", "Veredicto", "InformeRevisorJson", "FallosDeReglas", "CambiosJson", "PuentesJson", "DudasJson", "AceptadaPorEduardo", "CosteUsd", "FechaAlta", "Inicio", "FechaEstado", "Fin", "Error", "EstadoAlFallar") VALUES
                (5, 7, 'Lista', 2, 0, 0, 'CVs/CV_Ejemplo_NET.docx', 'NET', 1, 'Correo', 'rrhh@acme.example', 'Semana 2026-11-30 (30 nov - 6 dic)', 'Lista', '{}', 0, '["c"]', NULL, NULL, 0, '0.8123', '2026-12-03 08:00:00', '2026-12-03 08:00:01', '2026-12-03 08:20:00', '2026-12-03 08:20:00', NULL, NULL),
                (6, 8, 'Error', 1, 0, 0, 'CVs/CV_Ejemplo_NET.docx', 'NET', 0, NULL, NULL, 'Semana 2026-11-30 (30 nov - 6 dic)', NULL, NULL, 0, NULL, NULL, NULL, 0, '0.1', '2026-12-03 10:00:00', NULL, '2026-12-03 10:05:00', '2026-12-03 10:05:00', 'Se acabó el tiempo.', 'Redactando');

            INSERT INTO "Documentos" ("Id", "CandidaturaId", "Tipo", "NombreArchivo", "RutaRelativa", "Encontrado", "Origen", "PreparacionId", "Vigente", "HashSha256", "Paginas", "FechaAlta") VALUES
                (20, 7, 'CV', 'CV_Acme.pdf', 'Candidaturas/S/CV_Acme.pdf', 1, 'Preparacion', 5, 1, 'aaa', 2, '2026-12-03 08:20:00'),
                (22, 7, 'Carta', 'Carta_Acme.pdf', 'Candidaturas/S/Carta_Acme.pdf', 1, 'Preparacion', 5, 1, 'bbb', 1, '2026-12-03 08:20:00');

            INSERT INTO "EjecucionesAgente" ("Id", "Tarea", "ParametrosJson", "Estado", "FechaAlta", "PresupuestoUsd", "TiempoMaximoSegundos", "CancelacionPedida", "CandidaturaId", "PreparacionId", "Paso", "CosteUsd", "Resumen") VALUES
                (30, 'Redactar', '{"preparacionId":5}', 'Ok', '2026-12-03 08:00:00', '1.0', 480, 0, 7, 5, 1, '0.6', 'CV y carta redactados.');
            """);

        _indicesAntes = Indices();
        _filasAntes = TablasDeAntes.ToDictionary(t => t, Contar);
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

    private long Contar(string tabla)
    {
        using var comando = _connection.CreateCommand();
        comando.CommandText = $"""SELECT COUNT(*) FROM "{tabla}" """;
        return (long)comando.ExecuteScalar()!;
    }

    /// <summary>Todos los índices con nombre de la BD, con el SQL que los crea.</summary>
    private Dictionary<string, string> Indices()
    {
        using var comando = _connection.CreateCommand();
        comando.CommandText = "SELECT name, sql FROM sqlite_master WHERE type = 'index' AND sql IS NOT NULL";
        using var lector = comando.ExecuteReader();
        var indices = new Dictionary<string, string>();
        while (lector.Read()) indices.Add(lector.GetString(0), lector.GetString(1));
        return indices;
    }

    private static Envio Nuevo(int candidaturaId = 7, int preparacionId = 5) =>
        Envio.Nuevo(candidaturaId, preparacionId, Cuenta, "rrhh@acme.example", "Candidatura: Desarrollador .NET – Ana",
            "Hola:\nAdjunto mi CV y mi carta.", [Cv, Carta], Ahora);

    /// <summary>
    /// Un envío en <paramref name="estado"/>: por su camino los que usa la F9 y, los de la F10 (a los que todavía no lleva
    /// ningún método), poniéndolo a mano.
    /// </summary>
    private static Envio En(EstadoEnvio estado)
    {
        var envio = Nuevo();
        switch (estado)
        {
            case EstadoEnvio.EsperaTuOk: break;
            case EstadoEnvio.Enviando: envio.EmpezarEnvio(Cuenta, Ahora); break;
            case EstadoEnvio.Enviada: envio.EmpezarEnvio(Cuenta, Ahora); envio.MarcarEnviada(Ahora); break;
            case EstadoEnvio.SinConfirmar: envio.EmpezarEnvio(Cuenta, Ahora); envio.DejarSinConfirmar("Sin respuesta", Ahora); break;
            case EstadoEnvio.Cancelada: envio.Cancelar(Ahora); break;
            case EstadoEnvio.Fallido:
                envio.EmpezarEnvio(Cuenta, Ahora);
                envio.DejarSinConfirmar("Sin respuesta", Ahora);
                envio.ConfirmarQueNoSalio(Ahora);
                break;
            default: typeof(Envio).GetProperty(nameof(Envio.Estado))!.SetValue(envio, estado); break;
        }
        Assert.Equal(estado, envio.Estado);
        return envio;
    }

    private async Task<int> GuardarAsync(Envio envio)
    {
        await using var db = new AppDbContext(_options);
        db.Envios.Add(envio);
        await db.SaveChangesAsync();
        return envio.Id;
    }

    [Fact]
    public async Task Migrar_NoPierdeNadaDeAntesYLaTablaNaceVacia()
    {
        Assert.All(TablasDeAntes, t => Assert.Equal(_filasAntes[t], Contar(t)));
        Assert.Equal([2L, 2L, 2L, 1L], new[] { "Candidaturas", "Preparaciones", "Documentos", "EjecucionesAgente" }.Select(t => _filasAntes[t]));

        await using var db = new AppDbContext(_options);
        Assert.Empty(await db.Envios.ToListAsync(cancellationToken: TestContext.Current.CancellationToken));

        var lista = await db.Preparaciones.AsNoTracking().SingleAsync(p => p.Id == 5, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((7, EstadoPreparacion.Lista, VeredictoRevision.Lista), (lista.CandidaturaId, lista.Estado, lista.Veredicto));
        Assert.Equal((CanalEnvio.Correo, "rrhh@acme.example"), (lista.CanalPrevisto, lista.DestinoCorreo));
        Assert.Equal(0.8123m, lista.CosteUsd);
        var fallida = await db.Preparaciones.AsNoTracking().SingleAsync(p => p.Id == 6, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((EstadoPreparacion.Error, EstadoPreparacion.Redactando), (fallida.Estado, fallida.EstadoAlFallar));
        Assert.Equal("Se acabó el tiempo.", fallida.Error);

        var documentos = await db.Documentos.AsNoTracking().OrderBy(d => d.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal([20, 22], documentos.Select(d => d.Id));
        Assert.All(documentos, d => Assert.Equal((7, 5, true), (d.CandidaturaId, d.PreparacionId, d.Vigente)));
        Assert.Equal(["aaa", "bbb"], documentos.Select(d => d.HashSha256));

        var ejecucion = await db.EjecucionesAgente.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((30, TareaAgente.Redactar, 7, 5), (ejecucion.Id, ejecucion.Tarea, ejecucion.CandidaturaId, ejecucion.PreparacionId));
        Assert.Null(ejecucion.EnvioId);

        var candidatura = await db.Candidaturas.AsNoTracking().SingleAsync(c => c.Id == 7, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(EstadoCandidatura.Preparada, candidatura.Estado);

        using var comprobar = _connection.CreateCommand();
        comprobar.CommandText = "PRAGMA foreign_key_check;";
        using var lector = await comprobar.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        Assert.False(await lector.ReadAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Migrar_ConservaTodosLosIndicesYSoloAnadeLosTresDeEnvios()
    {
        // Los de DispositivosMovil y SuscripcionesAviso llegan con migraciones posteriores (los comprueban sus tests).
        var despues = Indices().Where(i => !i.Key.StartsWith("IX_DispositivosMovil_", StringComparison.Ordinal)
                && !i.Key.StartsWith("IX_SuscripcionesAviso_", StringComparison.Ordinal))
            .ToDictionary(i => i.Key, i => i.Value);
        string[] nuevos = ["IX_Envios_CandidaturaId", "IX_Envios_PreparacionId", AppDbContext.IndiceEnvioQueOcupa];

        Assert.Equal(_indicesAntes.Keys.Concat(nuevos).Order(StringComparer.Ordinal), despues.Keys.Order(StringComparer.Ordinal));
        Assert.All(_indicesAntes, antes => Assert.Equal(antes.Value, despues[antes.Key]));
        Assert.Equal("""CREATE INDEX "IX_Envios_CandidaturaId" ON "Envios" ("CandidaturaId")""", despues["IX_Envios_CandidaturaId"]);
        Assert.Equal("""CREATE INDEX "IX_Envios_PreparacionId" ON "Envios" ("PreparacionId")""", despues["IX_Envios_PreparacionId"]);
        // El filtro es el de la última migración (EnviosPortal le añade los estados de la F10: MigracionEnviosPortalTests).
        Assert.Equal(
            """CREATE UNIQUE INDEX "IX_Envios_CandidaturaId_Ocupa" ON "Envios" ("CandidaturaId") WHERE "Estado" IN ('Comprobando', 'Rellenando', 'EsperaTuOk', 'Enviando', 'Enviada', 'NecesitaTuAyuda', 'LoTerminasTu', 'SinConfirmar')""",
            despues[AppDbContext.IndiceEnvioQueOcupa]);
    }

    [Fact]
    public void DeshacerLaMigracion_QuitaLaTablaYDejaLoDeAntesComoEstaba()
    {
        using (var db = new AppDbContext(_options))
            db.GetService<IMigrator>().Migrate(MigracionAnterior);

        using var comando = _connection.CreateCommand();
        comando.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name LIKE '%Envios%'";
        Assert.Equal(0L, (long)comando.ExecuteScalar()!);
        Assert.Equal(_indicesAntes, Indices());
        Assert.All(TablasDeAntes, t => Assert.Equal(_filasAntes[t], Contar(t)));
    }

    [Fact]
    public void ElModelo_NoTieneCambiosSinMigracion()
    {
        using var db = new AppDbContext(_options);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    public static TheoryData<EstadoEnvio> TodosLosEstados() => new(Enum.GetValues<EstadoEnvio>());

    [Theory]
    [MemberData(nameof(TodosLosEstados))]
    public async Task OtroEnvioDeLaMismaCandidatura_SoloLoRechazaLaBdSiElPrimeroOcupa(EstadoEnvio estadoDelPrimero)
    {
        var primero = await GuardarAsync(En(estadoDelPrimero));
        var ocupa = estadoDelPrimero is not (EstadoEnvio.Cancelada or EstadoEnvio.Fallido or EstadoEnvio.OfertaCerrada);

        if (ocupa)
        {
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => GuardarAsync(Nuevo()));
            Assert.True(ErroresSqlite.EsViolacionUnica(error, out _));
            await using var db = new AppDbContext(_options);
            Assert.Equal([primero], await db.Envios.Select(e => e.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        }
        else
        {
            var segundo = await GuardarAsync(Nuevo());
            await using var db = new AppDbContext(_options);
            Assert.Equal([primero, segundo], await db.Envios.OrderBy(e => e.Id).Select(e => e.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        }

        // El de otra candidatura entra siempre.
        await GuardarAsync(Nuevo(candidaturaId: 8, preparacionId: 6));
    }

    [Fact]
    public async Task DecirQueNoSalio_DejaPrepararOtro_YNoSePuedeVolverAOcuparConOtroAbierto()
    {
        var idSinConfirmar = await GuardarAsync(En(EstadoEnvio.SinConfirmar));
        await using (var db = new AppDbContext(_options))
        {
            (await db.Envios.SingleAsync(e => e.Id == idSinConfirmar, cancellationToken: TestContext.Current.CancellationToken)).ConfirmarQueNoSalio(Ahora.AddMinutes(1));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        var idNuevo = await GuardarAsync(Nuevo());

        await using var lectura = new AppDbContext(_options);
        var envios = await lectura.Envios.AsNoTracking().OrderBy(e => e.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal([(idSinConfirmar, EstadoEnvio.Fallido), (idNuevo, EstadoEnvio.EsperaTuOk)], envios.Select(e => (e.Id, e.Estado)));
    }

    [Fact]
    public async Task DosEnviarCorreoALaVez_SoloGuardaElPrimero()
    {
        var id = await GuardarAsync(Nuevo());

        await using var unaPestana = new AppDbContext(_options);
        await using var otraPestana = new AppDbContext(_options);
        var primero = await unaPestana.Envios.SingleAsync(e => e.Id == id, cancellationToken: TestContext.Current.CancellationToken);
        var segundo = await otraPestana.Envios.SingleAsync(e => e.Id == id, cancellationToken: TestContext.Current.CancellationToken);

        primero.EmpezarEnvio(Cuenta, Ahora.AddMinutes(1));
        await unaPestana.SaveChangesAsync(TestContext.Current.CancellationToken);
        segundo.EmpezarEnvio(Cuenta, Ahora.AddMinutes(2));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => otraPestana.SaveChangesAsync(TestContext.Current.CancellationToken));

        await using var lectura = new AppDbContext(_options);
        var guardado = await lectura.Envios.AsNoTracking().SingleAsync(e => e.Id == id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((EstadoEnvio.Enviando, Cuenta, Ahora.AddMinutes(1)),
            (guardado.Estado, guardado.CuentaRemitente, guardado.ConfirmadoEn));
    }

    [Fact]
    public async Task EditarYEnviarALaVez_NoSeEnviaLoQueNoSeComprobo()
    {
        // Editar no cambia el estado: lo que delata que el borrador ya no es el que se cargó es su resumen.
        var id = await GuardarAsync(Nuevo());
        string resumenOriginal;

        await using var paraEditar = new AppDbContext(_options);
        await using var paraEnviar = new AppDbContext(_options);
        var editado = await paraEditar.Envios.SingleAsync(e => e.Id == id, cancellationToken: TestContext.Current.CancellationToken);
        var enviado = await paraEnviar.Envios.SingleAsync(e => e.Id == id, cancellationToken: TestContext.Current.CancellationToken);
        resumenOriginal = enviado.HashResumen;

        editado.EditarCorreo(Cuenta, "otra@acme.example", "Otro asunto", "Otro texto.", [Cv]);
        await paraEditar.SaveChangesAsync(TestContext.Current.CancellationToken);
        enviado.EmpezarEnvio(Cuenta, Ahora.AddMinutes(1));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => paraEnviar.SaveChangesAsync(TestContext.Current.CancellationToken));

        await using var lectura = new AppDbContext(_options);
        var guardado = await lectura.Envios.AsNoTracking().SingleAsync(e => e.Id == id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((EstadoEnvio.EsperaTuOk, "otra@acme.example", "Otro asunto"), (guardado.Estado, guardado.Destino, guardado.Asunto));
        Assert.NotEqual(resumenOriginal, guardado.HashResumen);
        Assert.Equal(editado.HashResumen, guardado.HashResumen);
        Assert.Null(guardado.ConfirmadoEn);
    }

    [Fact]
    public async Task UnEnvio_SeGuardaYSeLeeEntero()
    {
        var envio = En(EstadoEnvio.SinConfirmar);
        var id = await GuardarAsync(envio);

        await using var db = new AppDbContext(_options);
        var leido = await db.Envios.AsNoTracking().SingleAsync(e => e.Id == id, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal((7, 5), (leido.CandidaturaId, leido.PreparacionId));
        Assert.Equal((CanalEnvio.Correo, ModoEnvio.Manual, EstadoEnvio.SinConfirmar), (leido.Canal, leido.Modo, leido.Estado));
        Assert.Equal("rrhh@acme.example", leido.Destino);
        Assert.Equal("Candidatura: Desarrollador .NET – Ana", leido.Asunto);
        Assert.Equal("Hola:\nAdjunto mi CV y mi carta.", leido.Cuerpo);
        Assert.Equal([Cv, Carta], leido.LeerAdjuntos());
        Assert.Equal(envio.HashResumen, leido.HashResumen);
        Assert.Equal(leido.HashResumen, leido.CalcularResumen([Cv, Carta]));
        Assert.Equal(Cuenta, leido.CuentaRemitente);
        Assert.Equal((Ahora, Ahora, (DateTime?)Ahora), (leido.FechaAlta, leido.FechaEstado, leido.ConfirmadoEn));
        Assert.Equal(DateTimeKind.Utc, leido.ConfirmadoEn!.Value.Kind);
        Assert.Null(leido.FechaEnvio);
        Assert.Null(leido.TextoConfirmacion);
        Assert.Equal("Sin respuesta", leido.Error);

        // Los enums van como texto.
        using var comando = _connection.CreateCommand();
        comando.CommandText = """SELECT "Canal" || ' ' || "Modo" || ' ' || "Estado" FROM "Envios" """;
        Assert.Equal("Correo Manual SinConfirmar", comando.ExecuteScalar() as string);
    }

    [Fact]
    public async Task BorrarLaCandidatura_BorraSusEnviosYSusPreparaciones()
    {
        await GuardarAsync(En(EstadoEnvio.Cancelada));
        await GuardarAsync(En(EstadoEnvio.Enviada));
        var deOtra = await GuardarAsync(Nuevo(candidaturaId: 8, preparacionId: 6));

        await using (var db = new AppDbContext(_options))
            await db.Candidaturas.Where(c => c.Id == 7).ExecuteDeleteAsync(cancellationToken: TestContext.Current.CancellationToken);

        await using var lectura = new AppDbContext(_options);
        Assert.Equal([deOtra], await lectura.Envios.Select(e => e.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([6], await lectura.Preparaciones.Select(p => p.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task BorrarLaCandidatura_FuncionaAunqueOtraMigracionReconstruyaLasPreparaciones()
    {
        // Una migración futura que reconstruya Preparaciones (como hace EF en SQLite: tabla nueva, copiar, borrar la vieja
        // y renombrar) la deja creada después de Envios. Con una clave foránea que se comprobara fila a fila, la cascada
        // desde la candidatura podría borrar la preparación antes que sus envíos y fallar.
        await GuardarAsync(En(EstadoEnvio.Enviada));
        var deOtra = await GuardarAsync(Nuevo(candidaturaId: 8, preparacionId: 6));
        ReconstruirPreparaciones();

        await using (var db = new AppDbContext(_options))
            await db.Candidaturas.Where(c => c.Id == 7).ExecuteDeleteAsync(cancellationToken: TestContext.Current.CancellationToken);

        await using var lectura = new AppDbContext(_options);
        Assert.Equal([deOtra], await lectura.Envios.Select(e => e.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([6], await lectura.Preparaciones.Select(p => p.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        using var comprobar = _connection.CreateCommand();
        comprobar.CommandText = "PRAGMA foreign_key_check;";
        using var lector = await comprobar.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        Assert.False(await lector.ReadAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>Reconstruye la tabla Preparaciones como lo haría una migración de EF en SQLite, con sus índices.</summary>
    private void ReconstruirPreparaciones()
    {
        using var comando = _connection.CreateCommand();
        comando.CommandText = "SELECT sql FROM sqlite_master WHERE tbl_name = 'Preparaciones' AND sql IS NOT NULL ORDER BY type DESC, name";
        var sqls = new List<string>();
        using (var lector = comando.ExecuteReader())
            while (lector.Read()) sqls.Add(lector.GetString(0));
        var crearTabla = sqls[0];
        Assert.StartsWith("CREATE TABLE \"Preparaciones\"", crearTabla);
        var indices = sqls.Skip(1).ToList();
        Assert.Equal(2, indices.Count);

        var crearTemporal = crearTabla.Replace("\"Preparaciones\"", "\"ef_temp_Preparaciones\"");
        var crearIndices = string.Join("; ", indices);
        Ejecutar($"""
            PRAGMA foreign_keys = 0;
            {crearTemporal};
            INSERT INTO "ef_temp_Preparaciones" SELECT * FROM "Preparaciones";
            DROP TABLE "Preparaciones";
            ALTER TABLE "ef_temp_Preparaciones" RENAME TO "Preparaciones";
            {crearIndices};
            PRAGMA foreign_keys = 1;
            """);

        // Ahora Preparaciones está detrás de Envios en el esquema, como la dejaría esa migración.
        using var orden = _connection.CreateCommand();
        orden.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name IN ('Envios', 'Preparaciones') ORDER BY rowid";
        using var nombres = orden.ExecuteReader();
        var tablas = new List<string>();
        while (nombres.Read()) tablas.Add(nombres.GetString(0));
        Assert.Equal(["Envios", "Preparaciones"], tablas);
    }

    [Fact]
    public async Task BorrarUnaPreparacionConEnvios_LaBdLoRechazaYNoBorraNada()
    {
        var id = await GuardarAsync(En(EstadoEnvio.Enviada));

        await using (var db = new AppDbContext(_options))
        {
            var error = await Assert.ThrowsAsync<SqliteException>(() => db.Preparaciones.Where(p => p.Id == 5).ExecuteDeleteAsync(cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(SqliteConstraintForeignKey, error.SqliteExtendedErrorCode);
        }

        await using var lectura = new AppDbContext(_options);
        Assert.Equal([5, 6], await lectura.Preparaciones.OrderBy(p => p.Id).Select(p => p.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([id], await lectura.Envios.Select(e => e.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(2, await lectura.Documentos.CountAsync(d => d.PreparacionId == 5, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UnEnvioDeUnaCandidaturaODeUnaPreparacionQueNoExiste_LaBdLoRechaza()
    {
        await Assert.ThrowsAsync<DbUpdateException>(() => GuardarAsync(Nuevo(candidaturaId: 99)));
        await Assert.ThrowsAsync<DbUpdateException>(() => GuardarAsync(Nuevo(preparacionId: 99)));

        await using var lectura = new AppDbContext(_options);
        Assert.Empty(await lectura.Envios.ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
    }
}
