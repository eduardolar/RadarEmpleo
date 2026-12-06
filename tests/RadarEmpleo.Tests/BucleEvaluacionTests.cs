extern alias evaluador;

using System.Text.Json;
using System.Text.Json.Serialization;
using evaluador::RadarEmpleo.EvaluacionEncaje;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;

namespace RadarEmpleo.Tests;

/// <summary>
/// El bucle del evaluador del encaje (<c>tests/EvaluacionEncaje</c>) con el ejecutor falso: nunca lanza claude. Sobre todo,
/// que el resumen se escribe pase lo que pase.
/// </summary>
public sealed class BucleEvaluacionTests : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private readonly string _salida = Path.Combine(Path.GetTempPath(), $"radar-bucle-{Guid.NewGuid():N}");
    private readonly RelojFijo _reloj = new(new DateTime(2026, 11, 25, 20, 5, 52, DateTimeKind.Utc));
    private readonly EjecutorClaudeFalso _ejecutor;
    private readonly StringWriter _consola = new(), _errores = new();

    public BucleEvaluacionTests()
    {
        Directory.CreateDirectory(_salida);
        _ejecutor = new EjecutorClaudeFalso(_reloj);
        _ejecutor.Programar(TareaAgente.AnalizarEncaje, new RespuestaFalsa(CosteUsd: 0.10m,
            Salida: JsonSerializer.SerializeToElement(new { encaje = "Medio", pega = "Falsa." })));
    }

    public void Dispose()
    {
        try { Directory.Delete(_salida, recursive: true); } catch (IOException) { /* temporal */ }
    }

    private static readonly List<CasoConjunto> Casos =
    [
        new("oferta-01", "Empresa 1", "Puesto", null, null, Encaje.Medio, "Porque sí"),
        new("oferta-02", "Empresa 2", "Puesto", null, null, Encaje.Alto, "Porque sí"),
        new("oferta-03", "Empresa 3", "Puesto", null, null, Encaje.No, "Porque sí")
    ];

    private Task<int> Evaluar(CancellationToken corte = default, decimal tope = 5m) =>
        BucleEvaluacion.EjecutarAsync(
            new EntradaEvaluacion(DefinicionesTareas.AnalizarEncaje, Casos, caso => "Prompt de " + caso.Id, _salida, tope, "hash", Json),
            _ejecutor, _reloj, _consola, _errores, corte);

    private string Resumen => File.ReadAllText(Path.Combine(_salida, "resumen.md"));

    private List<ResultadoOferta> Resultados =>
        JsonSerializer.Deserialize<List<ResultadoOferta>>(File.ReadAllText(Path.Combine(_salida, "resultados.json")), Json)!;

    // Lo que hace el ejecutor en la oferta indicada, antes de responder.
    private void EnLaOferta(string id, Func<CancellationToken, Task> accion) =>
        _ejecutor.AntesDeResponder = (peticion, token) =>
            Path.GetFileName(peticion.CarpetaTrabajo) == id ? accion(token) : Task.CompletedTask;

    [Fact]
    public async Task Completa_Da0YElResumenConTodas()
    {
        var codigo = await Evaluar(TestContext.Current.CancellationToken);

        Assert.Equal(BucleEvaluacion.CodigoBien, codigo);
        Assert.Contains("Evaluadas: 3 de 3. Completa.", Resumen);
        Assert.DoesNotContain(BucleEvaluacion.ParadaEnCurso, Resumen);
        Assert.Equal(["oferta-01", "oferta-02", "oferta-03"], Resultados.Select(r => r.Id));
        Assert.Equal(3, _ejecutor.Peticiones.Count);
        Assert.Equal("", _errores.ToString());
    }

    [Fact]
    public async Task SiFallaEnLaOferta2_EscribeElResumenConLaPrimera_Da3_YLaExcepcionEnteraEnLaConsola()
    {
        EnLaOferta("oferta-02", _ => throw new IOException("Disco roto a mitad."));

        var codigo = await Evaluar(TestContext.Current.CancellationToken);

        Assert.Equal(BucleEvaluacion.CodigoError, codigo);
        var resumen = Resumen;
        Assert.Contains("Evaluadas: 1 de 3. Cortada por un error (Disco roto a mitad.).", resumen);
        Assert.Contains("La oferta en curso (oferta-02) no puntúa", resumen);
        Assert.Contains("sin que conste en el coste total", resumen);
        Assert.Contains("| oferta-01 | Medio | Medio |", resumen);
        Assert.Equal(["oferta-01"], Resultados.Select(r => r.Id));
        Assert.Equal(2, _ejecutor.Peticiones.Count); // la 3 no se lanza
        var errores = _errores.ToString();
        Assert.Contains("System.IO.IOException: Disco roto a mitad.", errores);
        Assert.Contains(" at ", errores); // la traza, no solo el mensaje
    }

    [Fact]
    public async Task SiFallaAlMontarElPrompt_TambienEscribeElResumen()
    {
        var codigo = await BucleEvaluacion.EjecutarAsync(
            new EntradaEvaluacion(DefinicionesTareas.AnalizarEncaje, Casos,
                caso => caso.Id == "oferta-02" ? throw new FileNotFoundException("Falta la oferta.") : "Prompt", _salida, 5m, "hash", Json),
            _ejecutor, _reloj, _consola, _errores, TestContext.Current.CancellationToken);

        Assert.Equal(BucleEvaluacion.CodigoError, codigo);
        Assert.Contains("Evaluadas: 1 de 3. Cortada por un error (Falta la oferta.).", Resumen);
        Assert.DoesNotContain("oferta en curso", Resumen); // no se llegó a lanzar
        Assert.Single(_ejecutor.Peticiones);
    }

    [Fact]
    public async Task TrasCadaOferta_DejaUnResumenParcialPorSiElProcesoMuereDeGolpe()
    {
        string? parcial = null;
        EnLaOferta("oferta-02", _ =>
        {
            parcial = Resumen;
            return Task.CompletedTask;
        });

        await Evaluar(TestContext.Current.CancellationToken);

        Assert.NotNull(parcial);
        Assert.Contains("Evaluadas: 1 de 3. " + BucleEvaluacion.ParadaEnCurso, parcial);
        Assert.Contains("| oferta-01 |", parcial);
        Assert.Contains("Completa.", Resumen); // el final lo sustituye
    }

    [Fact]
    public async Task CtrlCEnLaOferta2_Da130_NoLaPuntua_YAvisaDeQuePuedeHaberGastadoSinConstar()
    {
        using var corte = new CancellationTokenSource();
        EnLaOferta("oferta-02", async token =>
        {
            await corte.CancelAsync();
            await Task.Delay(Timeout.Infinite, token); // como claude, que muere con la cancelación
        });

        var codigo = await Evaluar(corte.Token);

        Assert.Equal(BucleEvaluacion.CodigoCtrlC, codigo);
        var resumen = Resumen;
        Assert.Contains("Evaluadas: 1 de 3. Cortada a mano (Ctrl+C).", resumen);
        Assert.Contains("La oferta en curso (oferta-02) no puntúa y su coste real no se conoce", resumen);
        Assert.Equal(["oferta-01"], Resultados.Select(r => r.Id));
        Assert.Equal(1, _ejecutor.Canceladas);
        // Sin coste conocido, la cortada cuenta su presupuesto entero (0,10 + 0,50).
        Assert.Contains($"Coste total: {0.60m:0.00} USD", resumen);
    }

    [Fact]
    public async Task CtrlCCuandoLaOferta2YaHaRespondido_LaCuentaYParaAntesDeLa3()
    {
        using var corte = new CancellationTokenSource();
        EnLaOferta("oferta-02", _ => corte.CancelAsync());

        var codigo = await Evaluar(corte.Token);

        Assert.Equal(BucleEvaluacion.CodigoCtrlC, codigo);
        Assert.Contains("Evaluadas: 2 de 3. Cortada a mano (Ctrl+C).", Resumen);
        Assert.DoesNotContain("oferta en curso", Resumen);
        Assert.Equal(["oferta-01", "oferta-02"], Resultados.Select(r => r.Id));
        Assert.Equal(2, _ejecutor.Peticiones.Count);
    }

    [Fact]
    public async Task SiNoPuedeEscribirElResumen_LoDiceEnLosErroresYNoTapaElCodigo3()
    {
        // Una carpeta con el nombre del resumen: ni el parcial ni el final se pueden escribir.
        Directory.CreateDirectory(Path.Combine(_salida, "resumen.md"));

        var codigo = await Evaluar(TestContext.Current.CancellationToken);

        Assert.Equal(BucleEvaluacion.CodigoError, codigo);
        var errores = _errores.ToString();
        Assert.Contains("No se ha podido escribir el resumen", errores);
        Assert.Single(_ejecutor.Peticiones); // el parcial de la 1 ya falla y corta
    }

    [Fact]
    public async Task CtrlCAntesDeEmpezar_Da130SinLanzarNada()
    {
        using var corte = new CancellationTokenSource();
        await corte.CancelAsync();

        var codigo = await Evaluar(corte.Token);

        Assert.Equal(BucleEvaluacion.CodigoCtrlC, codigo);
        Assert.Contains("Evaluadas: 0 de 3. Cortada a mano (Ctrl+C).", Resumen);
        Assert.DoesNotContain("oferta en curso", Resumen);
        Assert.Empty(_ejecutor.Peticiones);
    }

    [Fact]
    public async Task SinClaudeExe_Da2_DiceQueNoHaLanzadoNada_YNoCuentaGasto()
    {
        // El ejecutor de verdad con una ruta que no existe: no lanza ningún proceso.
        var ejecutor = new EjecutorClaudeCli(new OpcionesEjecutor(Path.Combine(_salida, "no-existe", "claude.exe"), [], _salida, 5m, ""),
            _reloj, Microsoft.Extensions.Logging.Abstractions.NullLogger<EjecutorClaudeCli>.Instance);

        var codigo = await BucleEvaluacion.EjecutarAsync(
            new EntradaEvaluacion(DefinicionesTareas.AnalizarEncaje, Casos, caso => "Prompt de " + caso.Id, _salida, 5m, "hash", Json),
            ejecutor, _reloj, _consola, _errores, TestContext.Current.CancellationToken);

        Assert.Equal(2, codigo);
        Assert.Contains("Evaluadas: 0 de 3. No se encuentra claude.exe (usa --ruta-claude). No se ha lanzado nada.", Resumen);
        Assert.Contains($"Coste total: {0m:0.00} USD", Resumen);
        Assert.Contains("No se ha lanzado nada.", _errores.ToString());
    }

    [Fact]
    public async Task ElTope_CortaAntesDeLanzarLaQueNoCabe_YDa0()
    {
        // 0,75 deja lanzar una (0,10 gastado); la segunda ya no cabe con su presupuesto y el margen.
        var codigo = await Evaluar(tope: 0.75m, corte: TestContext.Current.CancellationToken);

        Assert.Equal(BucleEvaluacion.CodigoBien, codigo);
        Assert.Contains("Evaluadas: 1 de 3. Cortada por el tope de gasto", Resumen);
        Assert.Single(_ejecutor.Peticiones);
    }
}
