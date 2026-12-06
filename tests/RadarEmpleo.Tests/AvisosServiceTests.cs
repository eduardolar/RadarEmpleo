using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using System.Security.Cryptography;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Avisos;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="AvisosService"/> con un reloj fijo y el emisor falso: la suscripción de cada móvil y el resumen del día (como
/// mucho uno al día, de 9:00 a 21:00, nada sin pendientes y solo con números). Datos inventados.
/// </summary>
public class AvisosServiceTests : ArnesSqliteTests
{
    private const string Endpoint = "https://fcm.googleapis.com/fcm/send/movil-de-prueba";

    /// <summary>Las 9:00 de Madrid del 28/10/2026 (ya en invierno, UTC+1).</summary>
    private static readonly DateTime Nueve = new(2026, 10, 28, 8, 0, 0, DateTimeKind.Utc);

    private readonly EmisorAvisosFalso _emisor = new();
    private readonly AvisosService _servicio;
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public AvisosServiceTests()
    {
        Reloj.AhoraUtc = Nueve;
        _servicio = new AvisosService(Factory, Reloj, _emisor, NullLogger<AvisosService>.Instance);
    }

    private async Task<int> MovilAsync(string nombre = "Móvil de Ana", bool desvinculado = false)
    {
        await using var db = CreateContext();
        var movil = new DispositivoMovil
        {
            Nombre = nombre, HashToken = ReglasMovil.Hash(nombre), FechaAlta = AhoraInicial,
            FechaRevocado = desvinculado ? AhoraInicial : null
        };
        db.DispositivosMovil.Add(movil);
        await db.SaveChangesAsync(_ct);
        return movil.Id;
    }

    /// <summary>Un móvil suscrito; con <paramref name="desvinculado"/>, desvinculado después (sin el disparador de la migración: la suscripción se queda).</summary>
    private async Task<int> SuscritoAsync(string nombre = "Móvil de Ana", bool desvinculado = false, string endpoint = Endpoint)
    {
        var id = await MovilAsync(nombre);
        await _servicio.SuscribirAsync(id, Peticion(endpoint), _ct);
        if (desvinculado)
        {
            await using var db = CreateContext();
            await db.DispositivosMovil.Where(d => d.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.FechaRevocado, (DateTime?)AhoraInicial), _ct);
        }
        return id;
    }

    private static SuscribirAvisosRequest Peticion(string? endpoint = Endpoint) =>
        new(endpoint, new ClavesAvisoRequest(ReglasAvisosTests.P256dh, ReglasAvisosTests.Auth));

    /// <summary>Un recordatorio a esa hora UTC, suelto o de una candidatura de «Inditec» en ese estado.</summary>
    private async Task RecordatorioAsync(DateTime fechaHora, TipoRecordatorio tipo = TipoRecordatorio.Otro, bool hecho = false,
        EstadoCandidatura? estado = null)
    {
        await using var db = CreateContext();
        Candidatura? candidatura = null;
        if (estado is { } e)
        {
            candidatura = Candidatura.Nueva(new Empresa { Nombre = "Inditec", NombreNormalizado = "inditec" }, "Backend .NET",
                AhoraInicial.AddDays(-5), Origen.Manual);
            candidatura.CambiarEstado(e, AhoraInicial.AddDays(-4), Origen.Manual, MotivoDescarte.Experiencia);
        }
        db.Recordatorios.Add(new Recordatorio { Candidatura = candidatura, Tipo = tipo, Titulo = "Llamar a Inditec", FechaHora = fechaHora, Hecho = hecho });
        await db.SaveChangesAsync(_ct);
    }

    /// <summary>Un borrador de correo (EsperaTuOk) de una candidatura de «Lumen».</summary>
    private async Task BorradorAsync()
    {
        await using var db = CreateContext();
        var candidatura = Candidatura.Nueva(new Empresa { Nombre = "Lumen", NombreNormalizado = "lumen" }, "Backend .NET",
            AhoraInicial.AddDays(-5), Origen.Manual);
        db.Candidaturas.Add(candidatura);
        await db.SaveChangesAsync(_ct);
        var preparacion = Preparacion.Nueva(candidatura.Id, "CV_Ana.docx", "NET", true, "Semana", AhoraInicial);
        db.Preparaciones.Add(preparacion);
        await db.SaveChangesAsync(_ct);
        db.Envios.Add(Envio.Nuevo(candidatura.Id, preparacion.Id, null, "rrhh@example.com", "Candidatura", "Hola",
            [new AdjuntoEnvio(1, "CV_Ana.pdf", 10, new string('a', 64))], AhoraInicial));
        await db.SaveChangesAsync(_ct);
    }

    private static string Cuerpo(string contenido) =>
        JsonDocument.Parse(contenido).RootElement.GetProperty("notification").GetProperty("body").GetString()!;

    private async Task<List<SuscripcionAviso>> SuscripcionesAsync()
    {
        await using var db = CreateContext();
        return await db.SuscripcionesAviso.AsNoTracking().OrderBy(s => s.Id).ToListAsync(_ct);
    }

    [Fact]
    public async Task ALasNueve_ConPendientes_MandaUnAvisoSoloConNumeros_YAlAbrirloVaAInicio()
    {
        await SuscritoAsync();
        await RecordatorioAsync(Nueve.AddHours(6));
        await RecordatorioAsync(Nueve.AddDays(-1), TipoRecordatorio.Seguimiento);
        // No cuentan: el de mañana, uno hecho y el de una candidatura descartada.
        await RecordatorioAsync(Nueve.AddDays(1));
        await RecordatorioAsync(Nueve, hecho: true);
        await RecordatorioAsync(Nueve, estado: EstadoCandidatura.Descartada);
        await BorradorAsync();

        Assert.Equal(1, await _servicio.EnviarResumenSiTocaAsync(_ct));

        var (destino, contenido) = Assert.Single(_emisor.Avisos);
        Assert.Equal(new DestinoAviso(Endpoint, ReglasAvisosTests.P256dh, ReglasAvisosTests.Auth), destino);
        Assert.Equal(AvisosService.Contenido("Hoy: 1 recordatorio y 1 seguimiento. 1 envío espera tu OK en el PC."), contenido);
        Assert.DoesNotContain("Inditec", contenido, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Lumen", contenido, StringComparison.OrdinalIgnoreCase);
        var notificacion = JsonDocument.Parse(contenido).RootElement.GetProperty("notification");
        Assert.Equal(("RadarEmpleo", "resumen-diario", "navigateLastFocusedOrOpen", "/"),
            (notificacion.GetProperty("title").GetString(), notificacion.GetProperty("tag").GetString(),
             notificacion.GetProperty("data").GetProperty("onActionClick").GetProperty("default").GetProperty("operation").GetString(),
             notificacion.GetProperty("data").GetProperty("onActionClick").GetProperty("default").GetProperty("url").GetString()));
        Assert.Equal(new DateOnly(2026, 10, 28), Assert.Single(await SuscripcionesAsync()).UltimoResumen);
    }

    [Fact]
    public async Task ComoMuchoUnoAlDia_YAlDiaSiguienteOtro()
    {
        await SuscritoAsync();
        await RecordatorioAsync(Nueve.AddDays(3));
        await RecordatorioAsync(Nueve.AddHours(1));

        Assert.Equal(1, await _servicio.EnviarResumenSiTocaAsync(_ct));
        Reloj.AhoraUtc = Nueve.AddHours(10);
        Assert.Equal(0, await _servicio.EnviarResumenSiTocaAsync(_ct));
        Reloj.AhoraUtc = Nueve.AddDays(1);
        Assert.Equal(1, await _servicio.EnviarResumenSiTocaAsync(_ct));

        Assert.Equal(["Hoy: 1 recordatorio.", "Hoy: 1 recordatorio."], _emisor.Avisos.Select(a => Cuerpo(a.Contenido)));
    }

    [Theory]
    [InlineData("2026-10-28T07:59:00Z")]
    [InlineData("2026-10-28T20:00:00Z")]
    public async Task FueraDeLas9ALas21_NoManda(string ahora)
    {
        await SuscritoAsync();
        await RecordatorioAsync(Nueve);
        Reloj.AhoraUtc = DateTime.Parse(ahora, null, System.Globalization.DateTimeStyles.AdjustToUniversal);

        Assert.Equal(0, await _servicio.EnviarResumenSiTocaAsync(_ct));
        Assert.Empty(_emisor.Avisos);
        Assert.Null(Assert.Single(await SuscripcionesAsync()).UltimoResumen);
    }

    [Fact]
    public async Task SinPendientes_NoManda_YEseDiaYaNoSale()
    {
        await SuscritoAsync();
        await RecordatorioAsync(Nueve.AddDays(1));

        Assert.Equal(0, await _servicio.EnviarResumenSiTocaAsync(_ct));
        await RecordatorioAsync(Nueve.AddHours(2));
        Reloj.AhoraUtc = Nueve.AddHours(1);
        Assert.Equal(0, await _servicio.EnviarResumenSiTocaAsync(_ct));

        Assert.Empty(_emisor.Avisos);
        Assert.Equal(new DateOnly(2026, 10, 28), Assert.Single(await SuscripcionesAsync()).UltimoResumen);
    }

    [Fact]
    public async Task UnMovilDesvinculado_NoRecibeNada()
    {
        await SuscritoAsync("Móvil viejo", desvinculado: true);
        await RecordatorioAsync(Nueve);

        Assert.Equal(0, await _servicio.EnviarResumenSiTocaAsync(_ct));
        Assert.Empty(_emisor.Avisos);
    }

    [Fact]
    public async Task LasSuscripcionesCaducadas_SeBorran()
    {
        await SuscritoAsync("Móvil de Ana");
        await SuscritoAsync("Tableta de Ana", endpoint: Endpoint + "-2");
        await RecordatorioAsync(Nueve);
        _emisor.Resultado = ResultadoAviso.Caducada;

        Assert.Equal(0, await _servicio.EnviarResumenSiTocaAsync(_ct));

        Assert.Equal(2, _emisor.Avisos.Count);
        Assert.Empty(await SuscripcionesAsync());
    }

    [Fact]
    public async Task TrasUnFallo_ReintentaALos10Minutos_YTrasTresLoDejaHastaManana()
    {
        await SuscritoAsync();
        await RecordatorioAsync(Nueve);
        _emisor.Resultado = ResultadoAviso.Fallo;

        await _servicio.EnviarResumenSiTocaAsync(_ct);
        Reloj.AhoraUtc = Nueve.AddMinutes(9);
        await _servicio.EnviarResumenSiTocaAsync(_ct);
        Assert.Single(_emisor.Avisos);
        Assert.Null(Assert.Single(await SuscripcionesAsync()).UltimoResumen);

        Reloj.AhoraUtc = Nueve.AddMinutes(10);
        await _servicio.EnviarResumenSiTocaAsync(_ct);
        Reloj.AhoraUtc = Nueve.AddMinutes(20);
        await _servicio.EnviarResumenSiTocaAsync(_ct);
        Assert.Equal(3, _emisor.Avisos.Count);
        Assert.Equal(new DateOnly(2026, 10, 28), Assert.Single(await SuscripcionesAsync()).UltimoResumen);

        Reloj.AhoraUtc = Nueve.AddMinutes(30);
        await _servicio.EnviarResumenSiTocaAsync(_ct);
        Assert.Equal(3, _emisor.Avisos.Count);

        _emisor.Resultado = ResultadoAviso.Entregado;
        Reloj.AhoraUtc = Nueve.AddDays(1);
        Assert.Equal(1, await _servicio.EnviarResumenSiTocaAsync(_ct));
    }

    [Fact]
    public async Task Suscribir_OtraVez_SustituyeLaAnterior_YQuitarLaBorra()
    {
        var id = await SuscritoAsync();
        await RecordatorioAsync(Nueve);
        await _servicio.EnviarResumenSiTocaAsync(_ct);

        Reloj.AhoraUtc = Nueve.AddHours(1);
        await _servicio.SuscribirAsync(id, Peticion(Endpoint + "-nuevo"), _ct);

        var suscripcion = Assert.Single(await SuscripcionesAsync());
        Assert.Equal((id, Endpoint + "-nuevo", Nueve.AddHours(1), (DateOnly?)null),
            (suscripcion.DispositivoMovilId, suscripcion.Endpoint, suscripcion.FechaAlta, suscripcion.UltimoResumen));

        await _servicio.QuitarAsync(id, _ct);
        Assert.Empty(await SuscripcionesAsync());
        await _servicio.QuitarAsync(id, _ct);
    }

    [Fact]
    public async Task Suscribir_ConUnaDireccionQueNoEsDeUnNavegador_Da400_SinGuardarNada()
    {
        var id = await MovilAsync();

        var error = await Assert.ThrowsAsync<ValidacionException>(() =>
            _servicio.SuscribirAsync(id, Peticion("https://192.168.1.10/avisos"), _ct));

        Assert.Equal(("endpoint", ReglasAvisos.MensajeEndpoint), (error.Campo, error.Message));
        Assert.Empty(await SuscripcionesAsync());
    }

    [Fact]
    public async Task UnaSuscripcionQueRevientaAlMandar_NoCortaLasDemas_NiLasYaAvisadasLoRecibenOtraVez()
    {
        await SuscritoAsync("Móvil de Ana");
        await SuscritoAsync("Tableta de Ana", endpoint: Endpoint + "-roto");
        await RecordatorioAsync(Nueve);
        var servicio = new AvisosService(Factory, Reloj, new EmisorQueRevienta(_emisor, Endpoint + "-roto"), NullLogger<AvisosService>.Instance);

        Assert.Equal(1, await servicio.EnviarResumenSiTocaAsync(_ct));
        Reloj.AhoraUtc = Nueve.AddMinutes(10);
        Assert.Equal(0, await servicio.EnviarResumenSiTocaAsync(_ct));

        Assert.Equal([Endpoint], _emisor.Avisos.Select(a => a.Destino.Endpoint));
        var suscripciones = await SuscripcionesAsync();
        Assert.Equal(new DateOnly?[] { new DateOnly(2026, 10, 28), null }, suscripciones.Select(s => s.UltimoResumen));
    }

    [Fact]
    public async Task SiSeCancelaAMitad_LosYaAvisadosQuedanGuardados()
    {
        await SuscritoAsync("Móvil de Ana");
        await SuscritoAsync("Tableta de Ana", endpoint: Endpoint + "-roto");
        await RecordatorioAsync(Nueve);
        var servicio = new AvisosService(Factory, Reloj, new EmisorQueRevienta(_emisor, Endpoint + "-roto", new OperationCanceledException()),
            NullLogger<AvisosService>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => servicio.EnviarResumenSiTocaAsync(_ct));

        Assert.Equal([Endpoint], _emisor.Avisos.Select(a => a.Destino.Endpoint));
        Assert.Equal(new DateOnly?[] { new DateOnly(2026, 10, 28), null }, (await SuscripcionesAsync()).Select(s => s.UltimoResumen));
    }

    [Fact]
    public async Task Suscribir_UnMovilYaDesvinculado_Da409_SinGuardarNada()
    {
        var id = await MovilAsync(desvinculado: true);

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => _servicio.SuscribirAsync(id, Peticion(), _ct));

        Assert.Equal((MensajesAvisos.MovilDesvinculado, "MovilNoVinculado"), (error.Message, error.Codigo));
        Assert.Empty(await SuscripcionesAsync());
    }

    [Fact]
    public async Task Suscribir_DosALaVezDelMismoMovil_QuedaUnaSola_ConLaUltima()
    {
        var id = await MovilAsync();
        var servicio = new AvisosService(FactoryAntesDeGuardar(async () =>
        {
            // La otra petición la crea entre la lectura y el guardado de esta.
            await using var db = CreateContext();
            db.SuscripcionesAviso.Add(new SuscripcionAviso
            {
                DispositivoMovilId = id, Endpoint = Endpoint + "-otra", P256dh = ReglasAvisosTests.P256dh, Auth = ReglasAvisosTests.Auth,
                FechaAlta = Nueve
            });
            await db.SaveChangesAsync(_ct);
        }), Reloj, _emisor, NullLogger<AvisosService>.Instance);

        await servicio.SuscribirAsync(id, Peticion(), _ct);

        Assert.Equal(Endpoint, Assert.Single(await SuscripcionesAsync()).Endpoint);
    }

    /// <summary>
    /// Emisor que lanza <paramref name="error"/> (por defecto, un cifrado imposible) al mandar a <paramref name="roto"/> y pasa
    /// lo demás al falso.
    /// </summary>
    private sealed class EmisorQueRevienta(EmisorAvisosFalso falso, string roto, Exception? error = null) : IEmisorAvisos
    {
        public string ClavePublica() => falso.ClavePublica();

        public Task<ResultadoAviso> EnviarAsync(DestinoAviso destino, string contenido, TimeSpan vigencia, CancellationToken cancelacion) =>
            destino.Endpoint == roto
                ? throw error ?? new CryptographicException("El punto no está en la curva.")
                : falso.EnviarAsync(destino, contenido, vigencia, cancelacion);
    }

    [Fact]
    public async Task ElServicioEnSegundoPlano_MandaElResumenAlArrancar()
    {
        await SuscritoAsync();
        await RecordatorioAsync(Nueve);
        using var resumen = new ResumenDiarioAvisos(_servicio, NullLogger<ResumenDiarioAvisos>.Instance);

        await resumen.StartAsync(_ct);
        try
        {
            await Esperar.HastaAsync(() => Task.FromResult(_emisor.Avisos.Count), n => n > 0, n => $"Sin aviso al arrancar ({n})");
        }
        finally
        {
            await resumen.StopAsync(CancellationToken.None);
        }
        Assert.Equal("Hoy: 1 recordatorio.", Cuerpo(Assert.Single(_emisor.Avisos).Contenido));
    }
}
