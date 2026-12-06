using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Services.Pdf;
using RadarEmpleo.Tests.Api;

namespace RadarEmpleo.Tests;

/// <summary>
/// El conversor a PDF sin Word: el falso, las reglas de las rutas y <see cref="ConversorPdfWord"/> contra
/// <c>ClaudeSimulado</c>, que aquí hace de <c>powershell.exe</c> (y de Word, cuando hay que matar uno). Nunca se abre
/// un Word de verdad: eso es <see cref="ConversorPdfWordRealTests"/>, y solo cuando se pide.
/// </summary>
public sealed class ConversorPdfTests : IDisposable
{
    private const string SinPaginas = "La conversión a PDF ha terminado sin decir cuántas páginas tiene el documento.";

    private readonly string _carpeta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"radar-pdf-tests-{Guid.NewGuid():N}")).FullName;
    private readonly string _docx;
    private readonly string _pdf;

    public ConversorPdfTests()
    {
        _docx = Ruta("CV de prueba.docx");
        _pdf = Ruta("CV de prueba.pdf");
        File.WriteAllText(_docx, "docx de mentira");
    }

    public void Dispose()
    {
        try { Directory.Delete(_carpeta, recursive: true); } catch (IOException) { /* temporal */ }
    }

    private static string Simulado => Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "ClaudeSimulado.exe" : "ClaudeSimulado");

    private string Ruta(string nombre) => Path.Combine(_carpeta, nombre);

    private static ConversorPdfWord Conversor(TimeSpan? tope, string nombreWord, params string[] opcionesSimulado) =>
        new(new OpcionesConversorPdf(Simulado, opcionesSimulado, tope ?? TimeSpan.FromSeconds(60), nombreWord), NullLogger<ConversorPdfWord>.Instance);

    private static ConversorPdfWord Conversor(params string[] opcionesSimulado) => Conversor(null, "WINWORD", opcionesSimulado);

    /// <summary>Lo que el proceso simulado escribe en su salida, como si fuera el script.</summary>
    private string[] Responde(string salida, string modo = "respuesta")
    {
        File.WriteAllText(Ruta("respuesta.txt"), salida);
        return [$"--sim:modo={modo}", $"--sim:respuesta={Ruta("respuesta.txt")}"];
    }

    private sealed record Registro(string[] Argumentos, string Entrada, Dictionary<string, string> Entorno);

    // ---------- El falso ----------

    [Fact]
    public async Task Falso_DejaUnPdfConLasPaginasProgramadasYApuntaLaLlamada()
    {
        var falso = new ConversorPdfFalso { PaginasWord = 2, PaginasPdf = 3 };

        var resultado = await falso.ConvertirAsync(_docx, _pdf, CancellationToken.None);

        Assert.Equal(new ResultadoConversionPdf(2, 3), resultado);
        Assert.Equal([(_docx, _pdf)], falso.Llamadas);
        var texto = Encoding.ASCII.GetString(File.ReadAllBytes(_pdf));
        Assert.StartsWith("%PDF-1.4\n", texto);
        Assert.Contains("/Kids [3 0 R 4 0 R 5 0 R] /Count 3 >>", texto);
        Assert.EndsWith("%%EOF\n", texto);
        // La tabla está donde dice startxref (las posiciones son bytes).
        var posicion = int.Parse(texto.Split("startxref\n")[1].Split('\n')[0], CultureInfo.InvariantCulture);
        Assert.StartsWith("xref\n0 6\n", texto[posicion..]);
        Assert.Equal("docx de mentira", File.ReadAllText(_docx));
    }

    [Fact]
    public async Task Falso_NoPisaUnPdfQueYaExiste()
    {
        File.WriteAllText(_pdf, "el de antes");
        var falso = new ConversorPdfFalso();

        var error = await Assert.ThrowsAsync<ConversionPdfException>(() => falso.ConvertirAsync(_docx, _pdf, CancellationToken.None));

        Assert.Equal(FalloConversionPdf.EntradaNoValida, error.Fallo);
        Assert.Equal("Ya existe un PDF con ese nombre y no se pisa.", error.Message);
        Assert.Equal("el de antes", File.ReadAllText(_pdf));
        Assert.Empty(falso.Llamadas);
    }

    [Fact]
    public async Task Falso_FueraDeLaCarpetaTemporal_NoEscribeNada()
    {
        // La «carpeta temporal» es otra: el destino queda fuera.
        var falso = new ConversorPdfFalso(Directory.CreateDirectory(Ruta("temporal")).FullName);

        var error = await Assert.ThrowsAsync<ConversionPdfException>(() => falso.ConvertirAsync(_docx, _pdf, CancellationToken.None));

        Assert.Equal(FalloConversionPdf.NoDisponible, error.Fallo);
        Assert.Equal("El conversor falso solo deja PDF bajo la carpeta temporal del sistema.", error.Message);
        Assert.False(File.Exists(_pdf));
    }

    [Fact]
    public async Task Falso_ConUnFalloProgramado_FallaAsiSinDejarPdf()
    {
        var falso = new ConversorPdfFalso { Fallo = FalloConversionPdf.TiempoAgotado };

        var error = await Assert.ThrowsAsync<ConversionPdfException>(() => falso.ConvertirAsync(_docx, _pdf, CancellationToken.None));

        Assert.Equal(FalloConversionPdf.TiempoAgotado, error.Fallo);
        Assert.False(File.Exists(_pdf));
        Assert.Equal([(_docx, _pdf)], falso.Llamadas);
    }

    // ---------- Las rutas ----------

    [Theory]
    [InlineData("", "x.pdf", "Faltan la ruta del documento o la del PDF.")]
    [InlineData("CV de prueba.docx", " ", "Faltan la ruta del documento o la del PDF.")]
    [InlineData("CV de prueba.doc", "x.pdf", "El documento que se pasa a PDF tiene que ser un .docx.")]
    [InlineData("CV de prueba.docx", "x.docx", "El archivo de destino tiene que ser un .pdf.")]
    [InlineData("no-existe.docx", "x.pdf", "No existe el documento que hay que pasar a PDF.")]
    [InlineData("CV de prueba.docx", "no-existe/x.pdf", "No existe la carpeta donde tiene que quedar el PDF.")]
    public async Task RutasQueNoValen_NoLanzanNadaYDicenPorQue(string docx, string pdf, string mensaje)
    {
        string Completa(string nombre) => string.IsNullOrWhiteSpace(nombre) ? nombre : Ruta(nombre);

        // Con un ejecutable que no existe: si llegara a lanzar, el fallo sería NoDisponible.
        var conversor = new ConversorPdfWord(new OpcionesConversorPdf(Ruta("no-hay.exe"), [], TimeSpan.FromSeconds(60)), NullLogger<ConversorPdfWord>.Instance);
        var error = await Assert.ThrowsAsync<ConversionPdfException>(() => conversor.ConvertirAsync(Completa(docx), Completa(pdf), CancellationToken.None));

        Assert.Equal(FalloConversionPdf.EntradaNoValida, error.Fallo);
        Assert.Equal(mensaje, error.Message);
        Assert.Equal(["CV de prueba.docx"], Directory.GetFileSystemEntries(_carpeta).Select(Path.GetFileName));
    }

    // ---------- ConversorPdfWord contra el proceso simulado ----------

    [Fact]
    public async Task LosArgumentosSonLosExactosYLasRutasVanEnElEntorno()
    {
        string[] opciones = [.. Responde("{\"pidWord\":999999999,\"inicioWord\":1}\n{\"paginasWord\":2,\"paginasPdf\":1}\n"),
            $"--sim:registro={Ruta("registro.json")}", $"--sim:archivo={_pdf}"];

        var resultado = await Conversor(opciones).ConvertirAsync(_docx, _pdf, CancellationToken.None);

        Assert.Equal(new ResultadoConversionPdf(2, 1), resultado);
        var registro = JsonSerializer.Deserialize<Registro>(File.ReadAllText(Ruta("registro.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        // El script va entero en -EncodedCommand (UTF-16 en base64), sin pasar por el disco; las rutas, en el entorno.
        Assert.Equal(["-NoProfile", "-NonInteractive", "-EncodedCommand", registro.Argumentos[3]], registro.Argumentos);
        Assert.Equal(ConversorPdfWord.Script, Encoding.Unicode.GetString(Convert.FromBase64String(registro.Argumentos[3])));
        Assert.Equal(new Dictionary<string, string> { ["RADAR_PDF_DOCX"] = _docx, ["RADAR_PDF_PDF"] = _pdf },
            registro.Entorno.OrderBy(v => v.Key).ToDictionary());
        Assert.Equal("", registro.Entrada);
        Assert.True(File.Exists(_pdf));
    }

    [Fact]
    public void Argumentos_SonSiempreLosMismosYCabenEnUnaLineaDeOrdenesDeWindows()
    {
        var argumentos = ConversorPdfWord.Argumentos;

        Assert.Equal(["-NoProfile", "-NonInteractive", "-EncodedCommand"], argumentos.Take(3));
        Assert.Equal(4, argumentos.Count);
        // Windows admite 32 767 caracteres en total, con la ruta de powershell.exe: que quede margen.
        Assert.True(argumentos[3].Length < 28_000, $"El script codificado ocupa {argumentos[3].Length} caracteres.");
    }

    [Fact]
    public async Task ConUnPdfQueYaExiste_NoLanzaNadaNiLoBorra()
    {
        File.WriteAllText(_pdf, "el de antes");
        var conversor = Conversor("--sim:modo=basura", $"--sim:registro={Ruta("registro.json")}");

        var error = await Assert.ThrowsAsync<ConversionPdfException>(() => conversor.ConvertirAsync(_docx, _pdf, CancellationToken.None));

        Assert.Equal(FalloConversionPdf.EntradaNoValida, error.Fallo);
        Assert.Equal("Ya existe un PDF con ese nombre y no se pisa.", error.Message);
        Assert.Equal("el de antes", File.ReadAllText(_pdf));
        Assert.False(File.Exists(Ruta("registro.json")));
    }

    [Fact]
    public async Task PasadoElTope_MataElProcesoYASuHijoYNoDejaPdfAMedias()
    {
        var cronometro = Stopwatch.StartNew();
        // El proceso deja un «PDF» y se cuelga 300 s; el tope es de 15 (que le dé tiempo a lanzar a su hijo aunque el equipo vaya cargado).
        var conversor = Conversor(TimeSpan.FromSeconds(15), "WINWORD", "--sim:modo=hijo", "--sim:segundos=300",
            $"--sim:pidhijo={Ruta("hijo.txt")}", $"--sim:archivo={_pdf}");

        var error = await Assert.ThrowsAsync<ConversionPdfException>(() => conversor.ConvertirAsync(_docx, _pdf, CancellationToken.None));

        Assert.Equal(FalloConversionPdf.TiempoAgotado, error.Fallo);
        Assert.Equal("Word no ha terminado de pasar el documento a PDF en 15 segundos.", error.Message);
        // Ni de lejos los 300 s que habría esperado.
        Assert.True(cronometro.Elapsed < TimeSpan.FromSeconds(100), $"Ha tardado {cronometro.Elapsed}.");
        Assert.False(File.Exists(_pdf));
        Assert.True(File.Exists(Ruta("hijo.txt")),
            "El proceso simulado no ha llegado a lanzar a su hijo antes del tope de 15 s: no se puede comprobar que el corte lo mata.");
        var hijo = int.Parse(File.ReadAllText(Ruta("hijo.txt")), CultureInfo.InvariantCulture);
        await Esperar.HastaAsync(() => !Vivo(hijo), $"Sigue vivo el hijo {hijo} del proceso cortado.");
    }

    [Fact]
    public async Task Cancelada_LanzaLaCancelacionYNoElTope()
    {
        using var cancelar = new CancellationTokenSource();
        var conversion = Conversor("--sim:modo=hijo", "--sim:segundos=300", $"--sim:pidhijo={Ruta("hijo.txt")}")
            .ConvertirAsync(_docx, _pdf, cancelar.Token);

        // Se cancela con el proceso ya en marcha: lo dice el archivo que escribe al lanzar a su hijo.
        await Esperar.HastaAsync(() => File.Exists(Ruta("hijo.txt")) || conversion.IsCompleted, "El proceso simulado no ha arrancado.");
        cancelar.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.False(File.Exists(_pdf));
    }

    [FactSoloWindows("el Word que anuncia el script solo existe en Windows")]
    public async Task PasadoElTope_MataElWordAnunciado()
    {
        using var word = LanzarWordFalso();
        try
        {
            var anuncio = $"{{\"pidWord\":{word.Id},\"inicioWord\":{word.StartTime.ToUniversalTime().Ticks}}}\n";
            // El «Word» de este test se llama ClaudeSimulado: no es hijo del proceso que se cuelga, como el de verdad.
            var conversor = Conversor(TimeSpan.FromSeconds(2), "ClaudeSimulado", [.. Responde(anuncio, "respuestayespera"), "--sim:segundos=300"]);
            WordAnunciado? avisado = null;
            conversor.AlAnunciarWord = anunciado => avisado = anunciado;

            var error = await Assert.ThrowsAsync<ConversionPdfException>(() => conversor.ConvertirAsync(_docx, _pdf, CancellationToken.None));

            Assert.Equal(FalloConversionPdf.TiempoAgotado, error.Fallo);
            Assert.Equal(new WordAnunciado(word.Id, word.StartTime.ToUniversalTime()), avisado);
            await Esperar.HastaAsync(() => word.HasExited, "El Word anunciado sigue vivo tras el tope.");
        }
        finally
        {
            Matar(word);
        }
    }

    [FactSoloWindows("el Word que anuncia el script solo existe en Windows")]
    public async Task PasadoElTope_UnProcesoAnunciadoQueNoEsWord_NoSeToca()
    {
        using var otro = LanzarWordFalso();
        try
        {
            var anuncio = $"{{\"pidWord\":{otro.Id},\"inicioWord\":{otro.StartTime.ToUniversalTime().Ticks}}}\n";
            // Con el nombre de verdad (WINWORD): el proceso anunciado se llama de otra forma.
            var conversor = Conversor(TimeSpan.FromSeconds(2), "WINWORD", [.. Responde(anuncio, "respuestayespera"), "--sim:segundos=300"]);

            await Assert.ThrowsAsync<ConversionPdfException>(() => conversor.ConvertirAsync(_docx, _pdf, CancellationToken.None));

            Assert.False(otro.HasExited);
        }
        finally
        {
            Matar(otro);
        }
    }

    [FactSoloWindows("el Word que anuncia el script solo existe en Windows")]
    public void MatarWordAnunciado_SoloSiCoincidenElPidElNombreYLaHoraDeInicioYNoEnsenaVentana()
    {
        using var word = LanzarWordFalso();
        try
        {
            var inicio = word.StartTime.ToUniversalTime();

            // Otro nombre, u otra hora de inicio (un pid reutilizado): no se toca.
            Assert.Equal(CorteWord.NoEsElMismo, ConversorPdfWord.MatarWordAnunciado(new WordAnunciado(word.Id, inicio), "WINWORD"));
            Assert.Equal(CorteWord.NoEsElMismo, ConversorPdfWord.MatarWordAnunciado(new WordAnunciado(word.Id, inicio.AddMinutes(-5)), "ClaudeSimulado"));
            Assert.Equal(CorteWord.NoEsElMismo, ConversorPdfWord.MatarWordAnunciado(new WordAnunciado(word.Id, inicio.AddMinutes(5)), "ClaudeSimulado"));
            // Un pid que no existe.
            Assert.Equal(CorteWord.NoEsElMismo, ConversorPdfWord.MatarWordAnunciado(new WordAnunciado(999_999_999, inicio), "ClaudeSimulado"));
            // Es el anunciado, pero enseña una ventana (puede tener un documento de Eduardo): tampoco.
            Assert.Equal(CorteWord.ConVentana, ConversorPdfWord.MatarWordAnunciado(new WordAnunciado(word.Id, inicio), "ClaudeSimulado", _ => true));
            Assert.False(word.HasExited);

            // Sin ventana (la comprobación de verdad: el proceso simulado no tiene ninguna), se mata y se espera a que acabe.
            Assert.Equal(CorteWord.Cerrado, ConversorPdfWord.MatarWordAnunciado(new WordAnunciado(word.Id, inicio), "ClaudeSimulado"));
            Assert.True(word.HasExited);
        }
        finally
        {
            Matar(word);
        }
    }

    [Fact]
    public async Task UnaSalidaQueNoEsJson_DaUnErrorClaroYNoDejaPdf()
    {
        var conversor = Conversor("--sim:modo=basura", $"--sim:archivo={_pdf}");

        var error = await Assert.ThrowsAsync<ConversionPdfException>(() => conversor.ConvertirAsync(_docx, _pdf, CancellationToken.None));

        Assert.Equal(FalloConversionPdf.SalidaNoValida, error.Fallo);
        Assert.Equal(SinPaginas, error.Message);
        Assert.Equal("Código 0; la última línea no es un objeto JSON: «esto no es JSON <html>».", error.Detalle);
        Assert.False(File.Exists(_pdf));
    }

    [Fact]
    public async Task SiDiceLasPaginasPeroNoHayPdf_Falla()
    {
        var conversor = Conversor(Responde("{\"paginasWord\":1,\"paginasPdf\":1}"));

        var error = await Assert.ThrowsAsync<ConversionPdfException>(() => conversor.ConvertirAsync(_docx, _pdf, CancellationToken.None));

        Assert.Equal(FalloConversionPdf.SalidaNoValida, error.Fallo);
        Assert.Equal("La conversión ha terminado sin dejar el PDF.", error.Message);
    }

    [Fact]
    public async Task SinElEjecutable_DiceQueNoSePuedeEnEsteEquipo()
    {
        var conversor = new ConversorPdfWord(new OpcionesConversorPdf(Ruta("no-hay/powershell.exe"), [], TimeSpan.FromSeconds(60)), NullLogger<ConversorPdfWord>.Instance);

        var error = await Assert.ThrowsAsync<ConversionPdfException>(() => conversor.ConvertirAsync(_docx, _pdf, CancellationToken.None));

        Assert.Equal(FalloConversionPdf.NoDisponible, error.Fallo);
        Assert.Equal("En este equipo no se puede pasar el documento a PDF: hace falta Windows con Word.", error.Message);
    }

    // ---------- Lo que dice el script ----------

    [Theory]
    [InlineData("{\"paginasWord\":1,\"paginasPdf\":2}", 1, 2)]
    [InlineData("{\"pidWord\":1234,\"inicioWord\":639000000000000000}\r\n{\"paginasWord\":3,\"paginasPdf\":3}\r\n", 3, 3)]
    [InlineData("\uFEFF{\"paginasWord\":1,\"paginasPdf\":1}\n\n", 1, 1)]
    public void Interpretar_LeeLasPaginasDeLaUltimaLinea(string salida, int paginasWord, int paginasPdf) =>
        Assert.Equal(new ResultadoConversionPdf(paginasWord, paginasPdf), ConversorPdfWord.Interpretar(salida, 0));

    [Theory]
    [InlineData("")]
    [InlineData("esto no es JSON")]
    [InlineData("{\"paginasWord\":1,\"paginasPdf\":")]
    [InlineData("[1,1]")]
    [InlineData("{\"paginasWord\":1}")]
    [InlineData("{\"paginasWord\":0,\"paginasPdf\":1}")]
    [InlineData("{\"paginasWord\":\"1\",\"paginasPdf\":1}")]
    [InlineData("{\"paginasWord\":1.5,\"paginasPdf\":1}")]
    // Solo el anuncio del Word: el script no ha llegado a contar.
    [InlineData("{\"pidWord\":1234,\"inicioWord\":639000000000000000}")]
    // Las páginas y, después, basura.
    [InlineData("{\"paginasWord\":1,\"paginasPdf\":1}\nAviso de PowerShell")]
    public void Interpretar_UnaSalidaMalFormada_DaSalidaNoValida(string salida)
    {
        var error = Assert.Throws<ConversionPdfException>(() => ConversorPdfWord.Interpretar(salida, 0));

        Assert.Equal(FalloConversionPdf.SalidaNoValida, error.Fallo);
        Assert.Equal(SinPaginas, error.Message);
    }

    [Fact]
    public void Interpretar_ConCodigoDeErrorAunqueTraigaPaginas_NoVale()
    {
        var error = Assert.Throws<ConversionPdfException>(() => ConversorPdfWord.Interpretar("{\"paginasWord\":1,\"paginasPdf\":1}", 1));

        Assert.Equal(FalloConversionPdf.SalidaNoValida, error.Fallo);
        Assert.Equal("Código 1 con las páginas en la salida.", error.Detalle);
    }

    [Fact]
    public void Interpretar_ElErrorDelScript_EsUnErrorDeWordYSuTextoSoloVaAlDetalle()
    {
        var error = Assert.Throws<ConversionPdfException>(() =>
            ConversorPdfWord.Interpretar("{\"pidWord\":8,\"inicioWord\":5}\n{\"error\":\"El archivo C:\\\\x\\\\CV.docx está dañado\"}\n", 1));

        Assert.Equal(FalloConversionPdf.ErrorDeWord, error.Fallo);
        Assert.Equal("Word no ha podido pasar el documento a PDF.", error.Message);
        // La ruta no llega al log: lleva el usuario de Windows y el nombre de la persona.
        Assert.Equal("Código 1: El archivo <ruta> está dañado", error.Detalle);
    }

    [Fact]
    public void LeerAnuncio_SacaElPidYLaHoraDeInicioONada()
    {
        var inicio = new DateTime(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);

        var anuncio = ConversorPdfWord.LeerAnuncio($"ruido\n{{\"pidWord\":1234,\"inicioWord\":{inicio.Ticks}}}\n");

        Assert.Equal(new WordAnunciado(1234, inicio), anuncio);
        Assert.Equal(DateTimeKind.Utc, anuncio!.InicioUtc.Kind);
        Assert.Null(ConversorPdfWord.LeerAnuncio(""));
        Assert.Null(ConversorPdfWord.LeerAnuncio("{\"paginasWord\":1,\"paginasPdf\":1}"));
        Assert.Null(ConversorPdfWord.LeerAnuncio("{\"pidWord\":0,\"inicioWord\":5}"));
        Assert.Null(ConversorPdfWord.LeerAnuncio("{\"pidWord\":\"1234\",\"inicioWord\":5}"));
        Assert.Null(ConversorPdfWord.LeerAnuncio("{\"pidWord\":1234}"));
        Assert.Null(ConversorPdfWord.LeerAnuncio("{\"pidWord\":1234,\"inicioWord\":-1}"));
    }

    [Fact]
    public void Avisos_SonLasLineasDeAvisoDelScript()
    {
        Assert.Equal(["No se ha podido saber cual es el WINWORD.EXE creado."],
            ConversorPdfWord.Avisos("{\"aviso\":\"No se ha podido saber cual es el WINWORD.EXE creado.\"}\n{\"paginasWord\":1,\"paginasPdf\":1}\n"));
        Assert.Empty(ConversorPdfWord.Avisos("ruido\n{\"aviso\":7}\n{\"pidWord\":8,\"inicioWord\":5}"));
    }

    // ---------- El script embebido y la configuración ----------

    [Fact]
    public void ElScriptEmbebido_AbreUnWordNuevoOcultoSinMacrosYSoloCierraLoSuyo()
    {
        var script = ConversorPdfWord.Script;

        // Windows PowerShell 5.1 lee un .ps1 sin BOM como ANSI: solo ASCII.
        Assert.DoesNotContain(script, c => c > 127);
        Assert.Contains("$word = New-Object -ComObject Word.Application", script);
        Assert.Contains("$word.Visible = $false", script);
        Assert.Contains("$word.DisplayAlerts = 0", script);
        Assert.Contains("$word.AutomationSecurity = 3", script);
        // Solo lectura, sin conversión ni recientes, con claves de relleno (también la de escritura) y sin diálogo de codificación.
        Assert.Contains("$word.Documents.Open([ref]$Docx, [ref]$false, [ref]$true, [ref]$false, [ref]$clave, [ref]$clave, [ref]$false,", script);
        Assert.Contains("[ref]$clave, [ref]$clave, [ref]0, [ref]65001, [ref]$true, [ref]$false, [ref]0, [ref]$true)", script);
        // Las rutas le llegan por el entorno; su Word es el nuevo que lleva -Embedding, con el manejador abierto.
        Assert.Contains("$Docx = $env:RADAR_PDF_DOCX", script);
        Assert.Contains("$Pdf = $env:RADAR_PDF_PDF", script);
        Assert.Contains("$_.CommandLine -match '[-/]Embedding'", script);
        Assert.Contains("$null = $proceso.Handle", script);
        // Si deja la instancia abierta para Eduardo, con las macros como estaban.
        Assert.Contains("$word.AutomationSecurity = $seguridadAntes", script);
        Assert.Contains("$documento.ComputeStatistics(2)", script);
        Assert.Contains("$documento.ExportAsFixedFormat($Pdf, 17, $false)", script);
        Assert.Contains("[Windows.Data.Pdf.PdfDocument]::LoadFromFileAsync", script);
        // Un solo Quit(), y solo de la instancia que ha creado y que sigue sin más documentos.
        Assert.Equal(2, script.Split("$word.Quit(").Length);
        Assert.Contains("if ($esNuestra) {", script);
        Assert.Contains("if ($quedan -eq 0) {", script);
        // Nada que pueda alcanzar a un Word ajeno: ni se engancha a uno abierto ni mata por nombre.
        Assert.DoesNotContain("GetActiveObject", script);
        Assert.DoesNotContain("Stop-Process", script);
        Assert.DoesNotContain("taskkill", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PorDefecto_ElTopeEsDe90SegundosYSoloSeMataUnWinword()
    {
        var opciones = OpcionesConversorPdf.PorDefecto();

        Assert.Equal(TimeSpan.FromSeconds(90), opciones.TiempoMaximo);
        Assert.Equal("WINWORD", opciones.NombreProcesoWord);
        Assert.Empty(opciones.ArgumentosPrevios);
        Assert.Equal("powershell.exe", Path.GetFileName(opciones.RutaPowerShell));
    }

    [Fact]
    public void Configuracion_ConElEjecutorFalsoElConversorTambienEsElFalso()
    {
        using var servicios = new ServiceCollection().AddLogging().BuildServiceProvider();

        Assert.IsType<ConversorPdfFalso>(ConfiguracionAgentes.ConversorPdf(servicios, new OpcionesAgentes { Ejecutor = TipoEjecutor.Falso }));
        // El de Word se monta sin lanzar nada: solo al pedirle una conversión.
        Assert.IsType<ConversorPdfWord>(ConfiguracionAgentes.ConversorPdf(servicios, new OpcionesAgentes { Ejecutor = TipoEjecutor.Cli }));
    }

    [Fact]
    public void EnLosTestsDeLaApi_ElConversorEsElFalso()
    {
        using var fabrica = new FabricaApi();

        Assert.IsType<ConversorPdfFalso>(fabrica.Services.GetRequiredService<IConversorPdf>());
    }

    // ---------- Ayudas ----------

    /// <summary>Un proceso de verdad que no termina solo, con su manejador abierto: quien lo lanza lo mata en un finally.</summary>
    private static Process LanzarWordFalso()
    {
        var inicio = new ProcessStartInfo(Simulado) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true };
        inicio.ArgumentList.Add("--sim:modo=espera");
        inicio.ArgumentList.Add("--sim:segundos=300");
        var proceso = Process.Start(inicio)!;
        proceso.StandardInput.Close();
        return proceso;
    }

    private static void Matar(Process proceso)
    {
        try
        {
            if (!proceso.HasExited) proceso.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Ya había acabado.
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
