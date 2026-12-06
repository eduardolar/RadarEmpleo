using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="EjecutorClaudeCli"/> de verdad, contra <c>ClaudeSimulado</c> (un proceso que hace de claude.exe):
/// nunca se lanza un Claude real.
/// </summary>
public sealed class EjecutorClaudeCliTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-cli-{Guid.NewGuid():N}");
    private readonly RelojFijo _reloj = new(new DateTime(2026, 11, 16, 8, 0, 0, DateTimeKind.Utc));

    public EjecutorClaudeCliTests() => Directory.CreateDirectory(_carpeta);

    public void Dispose()
    {
        try { Directory.Delete(_carpeta, recursive: true); } catch (IOException) { /* temporal */ }
    }

    /// <summary>El ejecutable de ClaudeSimulado, que se copia junto a los tests.</summary>
    private static string Simulado => Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "ClaudeSimulado.exe" : "ClaudeSimulado");

    private string Ruta(string nombre) => Path.Combine(_carpeta, nombre);

    private EjecutorClaudeCli Ejecutor(params string[] opcionesSimulado) =>
        EjecutorEn(Simulado, opcionesSimulado);

    private EjecutorClaudeCli EjecutorEn(string ruta, params string[] opcionesSimulado) =>
        new(new OpcionesEjecutor(ruta, opcionesSimulado, _carpeta, 15m, "2.1.185"), _reloj, NullLogger<EjecutorClaudeCli>.Instance);

    private PeticionClaude Peticion(string entrada = "Responde solo OK", IReadOnlyList<string>? argumentos = null, TimeSpan? tiempo = null) =>
        new(TareaAgente.AnalizarEncaje, argumentos ?? ["-p", "--output-format", "json"], _carpeta, entrada,
            tiempo ?? TimeSpan.FromSeconds(60), Ruta("logs/ejecucion-1.log"));

    private static Task<RespuestaClaude> Ejecutar(EjecutorClaudeCli ejecutor, PeticionClaude peticion, CancellationToken cancelacion = default) =>
        ejecutor.EjecutarAsync(peticion, (_, _) => { }, cancelacion);

    private sealed record Registro(string[] Argumentos, string Entrada);

    private Registro LeerRegistro() =>
        JsonSerializer.Deserialize<Registro>(File.ReadAllText(Ruta("registro.json"), Encoding.UTF8), FabricaApiJson)!;

    private static readonly JsonSerializerOptions FabricaApiJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task LaEntradaLlegaEnteraEnUtf8()
    {
        var linea = "Peña «Informática» cobra 12 € — sí\n";
        var entrada = new StringBuilder();
        while (entrada.Length < 140_000) entrada.Append(linea);

        var respuesta = await Ejecutar(Ejecutor($"--sim:registro={Ruta("registro.json")}"), Peticion(entrada.ToString()), TestContext.Current.CancellationToken);

        Assert.True(respuesta.Correcta);
        Assert.Equal(entrada.ToString(), LeerRegistro().Entrada);
    }

    [Fact]
    public async Task LosArgumentosLleganUnoAUno()
    {
        string[] argumentos = ["-p", "--json-schema", """{"type":"object","properties":{"a b":{"type":"string"}}}""", "--tools", "",
            "--disallowedTools", "Read(./Documentos personales/**),Edit(./ofertas-enviadas.md)", "con \"comillas\" y \\barras\\"];

        await Ejecutar(Ejecutor($"--sim:registro={Ruta("registro.json")}"), Peticion(argumentos: argumentos), TestContext.Current.CancellationToken);

        Assert.Equal(argumentos, LeerRegistro().Argumentos);
    }

    [Fact]
    public async Task LeeStructuredOutputYElCoste()
    {
        var respuesta = await Ejecutar(Ejecutor(), Peticion(), TestContext.Current.CancellationToken);

        Assert.True(respuesta.Correcta);
        Assert.Null(respuesta.Fallo);
        Assert.Equal("success", respuesta.Subtipo);
        Assert.Equal(0.0184m, respuesta.CosteUsd);
        Assert.Equal(3, respuesta.Turnos);
        Assert.Equal("s-sim", respuesta.SesionId);
        Assert.Equal("«Peña» 12 €", respuesta.SalidaEstructurada!.Value.GetProperty("marca").GetString());
    }

    [Fact]
    public async Task SinStructuredOutput_LeeResultConVallasComoPlanB()
    {
        var respuesta = await Ejecutar(Ejecutor("--sim:modo=vallas"), Peticion(), TestContext.Current.CancellationToken);

        Assert.True(respuesta.Correcta);
        Assert.Equal("Peña", respuesta.SalidaEstructurada!.Value.GetProperty("texto").GetString());
    }

    [Fact]
    public async Task SalidaQueNoEsJson_DaSalidaNoValida()
    {
        var respuesta = await Ejecutar(Ejecutor("--sim:modo=basura"), Peticion(), TestContext.Current.CancellationToken);
        Assert.False(respuesta.Correcta);
        Assert.Equal(FalloClaude.SalidaNoValida, respuesta.Fallo);
    }

    [Fact]
    public async Task CodigoDeSalidaUno_DaCodigoSalida()
    {
        var respuesta = await Ejecutar(Ejecutor("--sim:modo=codigo1"), Peticion(), TestContext.Current.CancellationToken);
        Assert.Equal(FalloClaude.CodigoSalida, respuesta.Fallo);
    }

    [Fact]
    public async Task PresupuestoAgotado_ConCodigoUnoYJson_DaPresupuestoAgotadoConSuCoste()
    {
        var respuesta = await Ejecutar(Ejecutor("--sim:modo=presupuesto"), Peticion(), TestContext.Current.CancellationToken);
        Assert.False(respuesta.Correcta);
        Assert.Equal(FalloClaude.PresupuestoAgotado, respuesta.Fallo);
        Assert.Equal("error_max_budget_usd", respuesta.Subtipo);
        Assert.Equal(0.0167m, respuesta.CosteUsd);
    }

    [Fact]
    public async Task RutaQueNoExiste_DaNoInstalado()
    {
        var respuesta = await Ejecutar(EjecutorEn(Ruta("no-existe/claude.exe")), Peticion(), TestContext.Current.CancellationToken);
        Assert.Equal(FalloClaude.NoInstalado, respuesta.Fallo);
    }

    [Fact]
    public async Task AlEmpezar_RecibeElPidDelProceso()
    {
        var pid = 0;
        var inicio = DateTime.MinValue;
        await Ejecutor().EjecutarAsync(Peticion(), (p, i) => { pid = p; inicio = i; }, CancellationToken.None);

        Assert.True(pid > 0);
        Assert.Equal(DateTimeKind.Utc, inicio.Kind);
        Assert.True(Math.Abs((DateTime.UtcNow - inicio).TotalMinutes) < 5);
    }

    [Fact]
    public async Task TiempoAgotado_MataAlProcesoYASuHijo()
    {
        var pid = 0;
        var cronometro = Stopwatch.StartNew();
        var respuesta = await Ejecutor("--sim:modo=hijo", $"--sim:pidhijo={Ruta("hijo.txt")}")
            .EjecutarAsync(Peticion(tiempo: TimeSpan.FromSeconds(3)), (p, _) => pid = p, CancellationToken.None);

        Assert.Equal(FalloClaude.TiempoAgotado, respuesta.Fallo);
        Assert.Null(respuesta.CosteUsd);
        Assert.True(cronometro.Elapsed < TimeSpan.FromSeconds(30));
        await ComprobarMuertosAsync(pid, int.Parse(File.ReadAllText(Ruta("hijo.txt"))));
    }

    [Fact]
    public async Task Cancelacion_MataAlProcesoYASuHijo()
    {
        var pid = 0;
        using var cancelar = new CancellationTokenSource();
        var ejecucion = Ejecutor("--sim:modo=hijo", $"--sim:pidhijo={Ruta("hijo.txt")}")
            .EjecutarAsync(Peticion(), (p, _) => pid = p, cancelar.Token);

        // Se cancela cuando el hijo ya existe: lo dice el pid que escribe ClaudeSimulado al lanzarlo. Es un proceso de
        // verdad que no avisa de otra forma, así que se mira el archivo hasta que tiene el pid entero.
        var pidHijo = await Esperar.HastaAsync(() => Task.FromResult(LeerPid(Ruta("hijo.txt"))), p => p is not null,
            _ => "ClaudeSimulado no ha escrito el pid de su hijo.");
        cancelar.Cancel();
        var respuesta = await ejecucion;

        Assert.Equal(FalloClaude.Cancelado, respuesta.Fallo);
        await ComprobarMuertosAsync(pid, pidHijo!.Value);
    }

    [FactSoloWindows("el Job Object que mata al hijo solo existe en Windows, donde la app lanza los agentes")]
    public async Task UnHijoQueSeQuedaConLaSalida_MuereAlSalirElPrincipalYNoSeEspera()
    {
        var cronometro = Stopwatch.StartNew();
        var respuesta = await Ejecutar(Ejecutor("--sim:modo=hijoysale", $"--sim:pidhijo={Ruta("hijo.txt")}"), Peticion());

        Assert.True(respuesta.Correcta);
        // Sin cerrar el Job antes de leer, la lectura esperaría al hijo (o a los 10 s de margen).
        Assert.True(cronometro.Elapsed < TimeSpan.FromSeconds(8), $"Ha tardado {cronometro.Elapsed}.");
        await ComprobarMuertosAsync(int.Parse(File.ReadAllText(Ruta("hijo.txt"))));
    }

    [Fact]
    public async Task UnaSalidaEnorme_SeRecortaYDaSalidaNoValida()
    {
        var respuesta = await Ejecutar(Ejecutor("--sim:modo=grande"), Peticion(), TestContext.Current.CancellationToken);

        Assert.Equal(FalloClaude.SalidaNoValida, respuesta.Fallo);
        Assert.True(new FileInfo(Ruta("logs/ejecucion-1.log")).Length < EjecutorClaudeCli.MaximoSalida + 1024 * 1024);
    }

    [Fact]
    public async Task ElLogNoContieneElPrompt()
    {
        await Ejecutar(Ejecutor(), Peticion("DATO-SECRETO-DEL-PROMPT", ["-p", "--tools", ""]), TestContext.Current.CancellationToken);

        var log = await File.ReadAllTextAsync(Ruta("logs/ejecucion-1.log"), TestContext.Current.CancellationToken);
        Assert.DoesNotContain("DATO-SECRETO-DEL-PROMPT", log);
        Assert.Contains("-p --tools \"\"", log);
        Assert.Contains("--- stdout ---", log);
    }

    [Fact]
    public async Task LasPartes_SeApuntanUnaDetrasDeOtraEnElMismoLog()
    {
        await Ejecutar(Ejecutor(), Peticion() with { Parte = "1 de 2" }, TestContext.Current.CancellationToken);
        await Ejecutar(Ejecutor(), Peticion() with { Parte = "2 de 2" }, TestContext.Current.CancellationToken);

        var log = await File.ReadAllTextAsync(Ruta("logs/ejecucion-1.log"), TestContext.Current.CancellationToken);
        var primera = log.IndexOf("AnalizarEncaje (parte 1 de 2) en ", StringComparison.Ordinal);
        var segunda = log.IndexOf("AnalizarEncaje (parte 2 de 2) en ", StringComparison.Ordinal);
        Assert.True(primera >= 0 && segunda > primera);
        Assert.Equal(2, log.Split("] Fin: código ").Length - 1);
    }

    [Fact]
    public async Task ConLaSalidaPrivada_ElLogNoGuardaResultNiStructuredOutputSoloSuResumen()
    {
        const string Centinela = "EMPRESA-CENTINELA-DEL-REGISTRO";
        var salida = $$$"""{"type":"result","subtype":"success","is_error":false,"num_turns":3,"total_cost_usd":0.42,"result":"{{{Centinela}}}","structured_output":{"cita":"{{{Centinela}}}"}}""";
        File.WriteAllText(Ruta("respuesta.json"), salida);

        var respuesta = await Ejecutar(Ejecutor("--sim:modo=respuesta", $"--sim:respuesta={Ruta("respuesta.json")}"),
            Peticion() with { SalidaPrivada = true }, TestContext.Current.CancellationToken);

        Assert.True(respuesta.Correcta);
        Assert.Equal(Centinela, respuesta.SalidaEstructurada!.Value.GetProperty("cita").GetString());
        var log = await File.ReadAllTextAsync(Ruta("logs/ejecucion-1.log"), TestContext.Current.CancellationToken);
        Assert.DoesNotContain(Centinela, log);
        Assert.Contains("subtype success, is_error false, coste 0.42, turnos 3, tokens: entrada ?", log);
        Assert.Contains($"{Encoding.UTF8.GetByteCount(salida)} bytes, sha256 ", log);
    }

    [Fact]
    public async Task ConLaSalidaPrivada_ElLogApuntaLosTokensYElModeloDeVerdad()
    {
        const string Centinela = "EMPRESA-CENTINELA-DEL-REGISTRO";
        var salida = """
            {"type":"result","subtype":"error_max_budget_usd","is_error":true,"num_turns":1,"total_cost_usd":0.567,"result":"CENTINELA",
             "usage":{"input_tokens":12,"cache_creation_input_tokens":30500,"cache_read_input_tokens":0,"output_tokens":32000},
             "modelUsage":{"claude-sonnet-4-5-20250929":{"inputTokens":12,"outputTokens":32000,"costUSD":0.567}}}
            """.Replace("CENTINELA", Centinela, StringComparison.Ordinal);
        File.WriteAllText(Ruta("respuesta.json"), salida);

        await Ejecutar(Ejecutor("--sim:modo=respuesta", $"--sim:respuesta={Ruta("respuesta.json")}"), Peticion() with { SalidaPrivada = true }, TestContext.Current.CancellationToken);

        var log = await File.ReadAllTextAsync(Ruta("logs/ejecucion-1.log"), TestContext.Current.CancellationToken);
        Assert.DoesNotContain(Centinela, log);
        Assert.Contains("turnos 1, tokens: entrada 12, caché escrita 30500, caché leída 0, salida 32000, modelo claude-sonnet-4-5-20250929.", log);
    }

    [Fact]
    public async Task ConLaSalidaPrivada_UnErrorSinTokensDeSalida_ApuntaSuResult_YSiEsElLimiteDeUsoLoDice()
    {
        var salida = """
            {"type":"result","subtype":"success","is_error":true,"num_turns":1,"total_cost_usd":0,"result":"Claude AI usage limit reached|1765000000",
             "usage":{"input_tokens":0,"cache_creation_input_tokens":0,"cache_read_input_tokens":0,"output_tokens":0}}
            """;
        File.WriteAllText(Ruta("respuesta.json"), salida);

        var respuesta = await Ejecutar(Ejecutor("--sim:modo=respuesta", $"--sim:respuesta={Ruta("respuesta.json")}"),
            Peticion() with { SalidaPrivada = true }, TestContext.Current.CancellationToken);

        Assert.Equal(FalloClaude.LimiteDeUso, respuesta.Fallo);
        var log = await File.ReadAllTextAsync(Ruta("logs/ejecucion-1.log"), TestContext.Current.CancellationToken);
        Assert.Contains("subtype success, is_error true, result «Claude AI usage limit reached|1765000000», coste 0, turnos 1, " +
            "tokens: entrada 0, caché escrita 0, caché leída 0, salida 0, modelo ?.", log);
    }

    [Theory]
    [InlineData("""{"is_error":false,"result":"CV de alguien"}""", "is_error false")]
    [InlineData("""{"is_error":true,"result":"Credit balance is too low"}""", "is_error true, result «Credit balance is too low»")]
    [InlineData("""{"is_error":true,"result":"You've hit your limit\n· resets 5pm","usage":{"output_tokens":0}}""",
        "is_error true, result «You've hit your limit · resets 5pm»")]
    // Con tokens de salida, el result puede llevar lo que ha escrito Claude (datos del CV): no se apunta.
    [InlineData("""{"is_error":true,"result":"Experiencia en Acme","usage":{"output_tokens":12}}""", "is_error true")]
    [InlineData("""{"is_error":true}""", "is_error true")]
    // Sin usage, solo el aviso del límite o un «API Error»; con usage sin output_tokens, nada.
    [InlineData("""{"is_error":true,"result":"API Error: 500 Internal server error"}""", "is_error true, result «API Error: 500 Internal server error»")]
    [InlineData("""{"is_error":true,"result":"Experiencia en Acme"}""", "is_error true")]
    [InlineData("""{"is_error":true,"result":"Prompt is too long","usage":{"input_tokens":3}}""", "is_error true")]
    [InlineData("""{"is_error":true,"result":"Prompt is too long","usage":{"output_tokens":0}}""", "is_error true, result «Prompt is too long»")]
    [InlineData("""{"result":"Hola"}""", "is_error ?")]
    [InlineData("no es json", "is_error ?")]
    public void ErrorDeLaSalida_SoloElResultDeUnErrorSinEscribirNada(string salida, string esperado) =>
        Assert.Equal(esperado, EjecutorClaudeCli.ErrorDeLaSalida(salida));

    [Fact]
    public void ErrorDeLaSalida_UnResultLargo_NoSeApunta() =>
        Assert.Equal("is_error true", EjecutorClaudeCli.ErrorDeLaSalida(
            JsonSerializer.Serialize(new { is_error = true, result = new string('x', EjecutorClaudeCli.LargoResultadoLog + 1) })));

    [Theory]
    [InlineData("no es json", "tokens ?, modelo ?")]
    [InlineData("[1]", "tokens ?, modelo ?")]
    [InlineData("""{"usage":{"output_tokens":"mucho"}}""", "tokens: entrada ?, caché escrita ?, caché leída ?, salida ?, modelo ?")]
    // Dos modelos, y un nombre con saltos y espacios que no puede ensuciar el log.
    [InlineData("""{"usage":{"input_tokens":1,"output_tokens":2},"modelUsage":{"claude-haiku-4-5":{},"otro\nmodelo [1m]":{}}}""",
        "tokens: entrada 1, caché escrita ?, caché leída ?, salida 2, modelo claude-haiku-4-5 y otromodelo[1m]")]
    public void Consumo_SoloTokensYModelosLimpios(string salida, string esperado) =>
        Assert.Equal(esperado, EjecutorClaudeCli.Consumo(salida));

    [Fact]
    public async Task Version_LaLeeYLaGuarda()
    {
        var ejecutor = Ejecutor();
        Assert.Equal("2.1.185", await ejecutor.VersionAsync(CancellationToken.None));
        Assert.Equal("2.1.185", await ejecutor.VersionAsync(CancellationToken.None));
        Assert.Null(await EjecutorEn(Ruta("no-existe.exe")).VersionAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("""{"type":"result","subtype":"success","is_error":false,"result":"Hola","total_cost_usd":0.01}""", 0, null)]
    [InlineData("""{"type":"result","subtype":"error_during_execution","is_error":true}""", 1, FalloClaude.ErrorDeClaude)]
    [InlineData("""{"type":"result","subtype":"success","is_error":false}""", 2, FalloClaude.CodigoSalida)]
    // El límite de uso de la suscripción y la falta de créditos, en sus distintas formas.
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"Claude AI usage limit reached|1765000000"}""", 1, FalloClaude.LimiteDeUso)]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"5-hour limit reached ∙ resets 3pm"}""", 1, FalloClaude.LimiteDeUso)]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"You've hit your weekly limit · resets Dec 8"}""", 1, FalloClaude.LimiteDeUso)]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"Credit balance is too low"}""", 1, FalloClaude.LimiteDeUso)]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"Prompt is too long"}""", 1, FalloClaude.ErrorDeClaude)]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"Input exceeds the context limit"}""", 1, FalloClaude.ErrorDeClaude)]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"Context limit reached"}""", 1, FalloClaude.ErrorDeClaude)]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"context limit exceeded"}""", 1, FalloClaude.ErrorDeClaude)]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"You've hit the context limit"}""", 1, FalloClaude.ErrorDeClaude)]
    // Con tokens de salida, el result es de Claude aunque hable de límites; sin escribir nada, sí es el aviso.
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"Rate limit reached","usage":{"output_tokens":40}}""", 1, FalloClaude.ErrorDeClaude)]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"Rate limit reached","usage":{"output_tokens":0}}""", 1, FalloClaude.LimiteDeUso)]
    [InlineData("""{"type":"result","subtype":"error_max_budget_usd","is_error":true,"result":"usage limit reached"}""", 1, FalloClaude.PresupuestoAgotado)]
    [InlineData("""[1]""", 0, FalloClaude.SalidaNoValida)]
    public void Interpretar(string salida, int codigo, FalloClaude? fallo)
    {
        var respuesta = EjecutorClaudeCli.Interpretar(salida, codigo);
        Assert.Equal(fallo, respuesta.Fallo);
        Assert.Equal(fallo is null, respuesta.Correcta);
    }

    [Theory]
    [InlineData("0.01", "0.01")]
    [InlineData("0", "0")]
    [InlineData("-0.01", null)]
    [InlineData("-1e3", null)]
    [InlineData("\"0.01\"", null)]
    [InlineData("1e400", null)]
    public void Interpretar_UnCosteNegativoOIlegible_QuedaSinSaberse(string coste, string? esperado)
    {
        var respuesta = EjecutorClaudeCli.Interpretar(
            $$"""{"type":"result","subtype":"success","is_error":false,"result":"Hola","total_cost_usd":{{coste}}}""", 0);

        Assert.True(respuesta.Correcta);
        Assert.Equal(esperado is null ? null : decimal.Parse(esperado, System.Globalization.CultureInfo.InvariantCulture), respuesta.CosteUsd);
    }

    /// <summary>
    /// Espera a que mueran: matar el árbol no espera a que Windows los cierre y no hay otra señal que preguntar por ellos.
    /// </summary>
    private static Task ComprobarMuertosAsync(params int[] pids) =>
        Esperar.HastaAsync(() => Task.FromResult(pids.Where(Vivo).ToArray()), vivos => vivos.Length == 0,
            vivos => $"Siguen vivos los procesos {string.Join(", ", vivos)}.");

    /// <summary>El pid del archivo, o null si aún no existe o está a medio escribir.</summary>
    private static int? LeerPid(string ruta)
    {
        try
        {
            return int.TryParse(File.ReadAllText(ruta), out var pid) ? pid : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static bool Vivo(int pid)
    {
        try
        {
            using var proceso = Process.GetProcessById(pid);
            return !proceso.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
