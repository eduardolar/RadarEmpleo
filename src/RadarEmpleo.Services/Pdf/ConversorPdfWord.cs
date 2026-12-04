using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Services.Agentes;

namespace RadarEmpleo.Services.Pdf;

/// <summary>Con qué lanza <see cref="ConversorPdfWord"/> la conversión.</summary>
/// <param name="RutaPowerShell">Ruta absoluta de <c>powershell.exe</c> (Windows PowerShell 5.1).</param>
/// <param name="ArgumentosPrevios">Solo para los tests: van delante de los de verdad (las opciones del proceso simulado).</param>
/// <param name="TiempoMaximo">El tope de una conversión; pasado, se mata el proceso y el Word que haya anunciado.</param>
/// <param name="NombreProcesoWord">El nombre que tiene que tener el proceso anunciado para poder matarlo. Solo lo cambian los tests.</param>
public sealed record OpcionesConversorPdf(
    string RutaPowerShell,
    IReadOnlyList<string> ArgumentosPrevios,
    TimeSpan TiempoMaximo,
    string NombreProcesoWord = "WINWORD")
{
    /// <summary>El tope de una conversión (plan de la F8).</summary>
    public static readonly TimeSpan TiempoMaximoPorDefecto = TimeSpan.FromSeconds(90);

    /// <summary>Las de la app: el PowerShell de Windows por su ruta completa (no el que salga del PATH) y 90 s.</summary>
    public static OpcionesConversorPdf PorDefecto() =>
        new(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), [], TiempoMaximoPorDefecto);
}

/// <summary>El Word que el script dice haber creado: su pid y su hora de inicio (UTC).</summary>
public sealed record WordAnunciado(int Pid, DateTime InicioUtc);

/// <summary>Qué ha pasado al ir a cerrar el Word de una conversión cortada.</summary>
public enum CorteWord
{
    /// <summary>Era el anunciado y se ha matado.</summary>
    Cerrado,
    /// <summary>Ya no existe, o ese pid es ahora de otro proceso (otro nombre u otra hora de inicio): no se toca.</summary>
    NoEsElMismo,
    /// <summary>Es el anunciado pero enseña una ventana: puede tener un documento de Eduardo. No se toca.</summary>
    ConVentana
}

/// <summary>
/// Pasa un .docx a PDF con Word, solo en Windows: lanza <c>powershell.exe -NoProfile -NonInteractive -EncodedCommand</c>
/// con el script embebido <c>scripts/convertir-pdf.ps1</c>, sin ventana, con los argumentos uno a uno
/// (<see cref="ProcessStartInfo.ArgumentList"/>) y con un tope de tiempo. El script no se escribe en el disco (nadie
/// puede cambiarlo entre que se escribe y se lanza, y no depende de la política de ejecución de scripts) y las rutas
/// le llegan en variables de entorno de ese proceso, como datos. El script crea un Word nuevo y oculto, con las macros
/// apagadas, abre el documento en solo lectura y solo cierra lo suyo.
/// <para>
/// <b>El Word no es hijo de PowerShell</b> (lo arranca COM): ni <see cref="Process.Kill(bool)"/> ni el
/// <see cref="TrabajoWindows"/> lo alcanzan. Por eso el script anuncia en su salida el pid y la hora de inicio del
/// <c>WINWORD.EXE</c> que ha creado, y si la conversión se corta (tope o cancelación) se mata ese proceso y ningún otro:
/// solo si sigue teniendo ese pid, ese nombre y esa hora de inicio, y no enseña ninguna ventana
/// (<see cref="MatarWordAnunciado"/>). Si no se puede cerrar, queda dicho en el log.
/// </para>
/// Las conversiones van de una en una: dos Word nuevos a la vez no dejarían saber cuál es el de cada una.
/// </summary>
public sealed class ConversorPdfWord(OpcionesConversorPdf opciones, ILogger<ConversorPdfWord> log) : IConversorPdf
{
    /// <summary>La variable de entorno del proceso lanzado con la ruta del .docx.</summary>
    public const string VariableDocx = "RADAR_PDF_DOCX";

    /// <summary>La variable de entorno del proceso lanzado con la ruta del PDF.</summary>
    public const string VariablePdf = "RADAR_PDF_PDF";

    private const string RecursoScript = "scripts/convertir-pdf.ps1";
    private static readonly UTF8Encoding Utf8SinBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly TimeSpan EsperaTrasMatar = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MargenInicio = TimeSpan.FromSeconds(1);
    private const int EsperaTrasCerrarWordMs = 5000;
    private static readonly Lazy<string> TextoScript = new(() => Encoding.ASCII.GetString(LeerScript()));
    // -EncodedCommand: el texto en UTF-16 (little endian) y en base64.
    private static readonly Lazy<string> ComandoCodificado = new(() => Convert.ToBase64String(Encoding.Unicode.GetBytes(TextoScript.Value)));

    private readonly SemaphoreSlim _turno = new(1, 1);

    /// <summary>El script embebido, tal cual se le pasa a PowerShell.</summary>
    public static string Script => TextoScript.Value;

    /// <summary>
    /// Los argumentos de <c>powershell.exe</c>, uno a uno y siempre los mismos: las rutas no van aquí, sino en
    /// <see cref="VariableDocx"/> y <see cref="VariablePdf"/>.
    /// </summary>
    public static IReadOnlyList<string> Argumentos => ["-NoProfile", "-NonInteractive", "-EncodedCommand", ComandoCodificado.Value];

    /// <summary>
    /// Se llama en cuanto el script anuncia el Word que ha creado, con la conversión todavía en marcha. Para los tests
    /// con Word de verdad, que así cortan en un momento conocido.
    /// </summary>
    public Action<WordAnunciado>? AlAnunciarWord { get; set; }

    public async Task<ResultadoConversionPdf> ConvertirAsync(string rutaDocx, string rutaPdf, CancellationToken cancelacion)
    {
        await _turno.WaitAsync(cancelacion);
        try
        {
            // Ya con el turno: lo que se comprueba (que el PDF no existe) sigue valiendo al lanzar.
            var (docx, pdf) = ReglasConversionPdf.Validar(rutaDocx, rutaPdf);
            if (!File.Exists(opciones.RutaPowerShell))
                throw new ConversionPdfException(FalloConversionPdf.NoDisponible,
                    "En este equipo no se puede pasar el documento a PDF: hace falta Windows con Word.");
            return await LanzarAsync(docx, pdf, cancelacion);
        }
        finally
        {
            _turno.Release();
        }
    }

    private async Task<ResultadoConversionPdf> LanzarAsync(string docx, string pdf, CancellationToken cancelacion)
    {
        using var proceso = new Process { StartInfo = Preparar(opciones.ArgumentosPrevios.Concat(Argumentos), docx, pdf) };
        using var trabajo = CrearTrabajo();
        // Justo antes de lanzar: solo se borrará un PDF que no estuviera ya (el de esta conversión, a medias o sin contar).
        var existia = File.Exists(pdf);
        try
        {
            proceso.Start();
        }
        catch (Win32Exception error)
        {
            throw new ConversionPdfException(FalloConversionPdf.NoDisponible, "No se ha podido lanzar la conversión a PDF.", error.Message);
        }

        try
        {
            return await SeguirAsync(proceso, trabajo, pdf, cancelacion);
        }
        catch
        {
            if (!existia) BorrarPdf(pdf);
            throw;
        }
    }

    private async Task<ResultadoConversionPdf> SeguirAsync(Process proceso, TrabajoWindows? trabajo, string pdf, CancellationToken cancelacion)
    {
        MeterEnTrabajo(trabajo, proceso);
        // Sin entrada: nada puede quedarse esperando a que alguien escriba.
        proceso.StandardInput.Close();
        WordAnunciado? anunciado = null;
        var salida = LeerSalidaAsync(proceso.StandardOutput, anuncio =>
        {
            anunciado = anuncio;
            AlAnunciarWord?.Invoke(anuncio);
        });
        var errores = proceso.StandardError.ReadToEndAsync(CancellationToken.None);

        using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancelacion);
        limite.CancelAfter(opciones.TiempoMaximo);
        try
        {
            await proceso.WaitForExitAsync(limite.Token);
            trabajo?.Dispose();
        }
        catch (OperationCanceledException)
        {
            Matar(proceso);
            trabajo?.Dispose();
            await EsperarFinAsync(proceso);
            // Muerto PowerShell, su salida está entera: ahí está (o no) el Word que había creado.
            await LeerConLimiteAsync(salida);
            CerrarWordDeLaCortada(anunciado);
            cancelacion.ThrowIfCancellationRequested();
            throw new ConversionPdfException(FalloConversionPdf.TiempoAgotado,
                $"Word no ha terminado de pasar el documento a PDF en {opciones.TiempoMaximo.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)} segundos.");
        }

        var textoSalida = await LeerConLimiteAsync(salida);
        var textoError = await LeerConLimiteAsync(errores);
        foreach (var aviso in Avisos(textoSalida)) log.LogWarning("Conversión a PDF: {Aviso}", DatosEnLog.SinRutas(aviso));
        try
        {
            var resultado = Interpretar(textoSalida, proceso.ExitCode);
            if (!File.Exists(pdf) || new FileInfo(pdf).Length == 0)
                throw new ConversionPdfException(FalloConversionPdf.SalidaNoValida, "La conversión ha terminado sin dejar el PDF.");
            return resultado;
        }
        catch (ConversionPdfException error)
        {
            log.LogWarning("Conversión a PDF fallida ({Fallo}): {Detalle} {Errores}", error.Fallo, error.Detalle, Recortar(DatosEnLog.SinRutas(textoError)!));
            throw;
        }
    }

    // Lo que pase con el Word de una conversión cortada queda siempre en el log, en claro.
    private void CerrarWordDeLaCortada(WordAnunciado? anunciado)
    {
        if (anunciado is null)
        {
            log.LogWarning("Conversión a PDF cortada sin saber qué Word había creado (el script no ha llegado a anunciarlo o no ha podido): " +
                "no se cierra ninguno. Puede haber quedado un WINWORD.EXE oculto.");
            return;
        }
        switch (MatarWordAnunciado(anunciado, opciones.NombreProcesoWord))
        {
            case CorteWord.Cerrado:
                log.LogWarning("Conversión a PDF cortada: se ha cerrado el Word oculto que había creado (pid {Pid}).", anunciado.Pid);
                break;
            case CorteWord.ConVentana:
                log.LogWarning("Conversión a PDF cortada: el Word que había creado (pid {Pid}) enseña una ventana y puede tener un documento abierto. " +
                    "NO se cierra: queda abierto.", anunciado.Pid);
                break;
            default:
                log.LogInformation("Conversión a PDF cortada: el Word que había creado (pid {Pid}) ya no está. No se cierra nada.", anunciado.Pid);
                break;
        }
    }

    /// <summary>
    /// Lee lo que ha dicho el script: su última línea tiene que ser <c>{"paginasWord":n,"paginasPdf":m}</c> con código 0.
    /// </summary>
    /// <exception cref="ConversionPdfException">
    /// <see cref="FalloConversionPdf.ErrorDeWord"/> si la última línea es <c>{"error":"…"}</c>;
    /// <see cref="FalloConversionPdf.SalidaNoValida"/> si no se entiende o las páginas no son números de 1 en adelante.
    /// </exception>
    public static ResultadoConversionPdf Interpretar(string salida, int codigoSalida)
    {
        var ultima = Lineas(salida).LastOrDefault();
        if (ultima is null || LeerObjeto(ultima) is not { } raiz)
            throw NoSeEntiende($"Código {codigoSalida}; la última línea no es un objeto JSON: «{Recortar(ultima ?? "")}».");
        if (raiz.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
            throw new ConversionPdfException(FalloConversionPdf.ErrorDeWord, "Word no ha podido pasar el documento a PDF.",
                $"Código {codigoSalida}: {Recortar(error.GetString()!)}");
        if (Paginas(raiz, "paginasWord") is not { } paginasWord || Paginas(raiz, "paginasPdf") is not { } paginasPdf)
            throw NoSeEntiende($"Código {codigoSalida}; faltan las páginas o no son números de 1 en adelante: «{Recortar(ultima)}».");
        if (codigoSalida != 0) throw NoSeEntiende($"Código {codigoSalida} con las páginas en la salida.");
        return new ResultadoConversionPdf(paginasWord, paginasPdf);
    }

    /// <summary>El Word que el script ha anunciado (<c>{"pidWord":n,"inicioWord":ticks}</c>), o null si no ha llegado a decirlo.</summary>
    public static WordAnunciado? LeerAnuncio(string salida)
    {
        foreach (var linea in Lineas(salida))
        {
            if (LeerObjeto(linea) is not { } raiz) continue;
            if (raiz.TryGetProperty("pidWord", out var pid) && pid.ValueKind == JsonValueKind.Number && pid.TryGetInt32(out var numero) && numero > 0
                && raiz.TryGetProperty("inicioWord", out var inicio) && inicio.ValueKind == JsonValueKind.Number && inicio.TryGetInt64(out var ticks)
                && ticks > 0 && ticks <= DateTime.MaxValue.Ticks)
                return new WordAnunciado(numero, new DateTime(ticks, DateTimeKind.Utc));
        }
        return null;
    }

    /// <summary>Lo que el script avisa (<c>{"aviso":"…"}</c>): que no ha podido saber cuál es su Word.</summary>
    public static IReadOnlyList<string> Avisos(string salida) =>
        [.. Lineas(salida).Select(LeerObjeto).OfType<JsonElement>()
            .Where(raiz => raiz.TryGetProperty("aviso", out var aviso) && aviso.ValueKind == JsonValueKind.String)
            .Select(raiz => Recortar(raiz.GetProperty("aviso").GetString()!))];

    /// <summary>
    /// Mata el Word anunciado solo si es el mismo proceso: mismo pid, que se llame <paramref name="nombreProceso"/> y que
    /// haya empezado a la hora anunciada (Windows reutiliza los pid). Lo primero es abrir su manejador: mientras está
    /// abierto, ese pid no puede pasar a otro proceso entre la comprobación y el corte. Y nunca si enseña una ventana:
    /// Windows puede haber metido en esa instancia un documento que Eduardo ha abierto mientras tanto; más vale dejar un
    /// Word de más que cerrarle uno.
    /// </summary>
    /// <param name="tieneVentana">Solo para los tests; por defecto, si el proceso tiene ventana principal.</param>
    public static CorteWord MatarWordAnunciado(WordAnunciado anuncio, string nombreProceso = "WINWORD", Func<Process, bool>? tieneVentana = null)
    {
        try
        {
            using var word = Process.GetProcessById(anuncio.Pid);
            _ = word.SafeHandle;
            if (word.HasExited) return CorteWord.NoEsElMismo;
            if (!string.Equals(word.ProcessName, nombreProceso, StringComparison.OrdinalIgnoreCase)) return CorteWord.NoEsElMismo;
            if ((word.StartTime.ToUniversalTime() - anuncio.InicioUtc).Duration() > MargenInicio) return CorteWord.NoEsElMismo;
            if ((tieneVentana ?? TieneVentanaPrincipal)(word)) return CorteWord.ConVentana;
            word.Kill();
            word.WaitForExit(EsperaTrasCerrarWordMs);
            return CorteWord.Cerrado;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Ya no existe o Windows no deja abrirlo: no es algo que se pueda (ni se deba) matar.
            return CorteWord.NoEsElMismo;
        }
    }

    private static bool TieneVentanaPrincipal(Process proceso)
    {
        proceso.Refresh();
        return proceso.MainWindowHandle != IntPtr.Zero;
    }

    /// <summary>Lee la salida línea a línea y avisa del Word anunciado en cuanto llega, sin esperar al final.</summary>
    private static async Task<string> LeerSalidaAsync(StreamReader lector, Action<WordAnunciado> alAnunciar)
    {
        var texto = new StringBuilder();
        var anunciado = false;
        while (await lector.ReadLineAsync() is { } linea)
        {
            texto.Append(linea).Append('\n');
            if (anunciado || LeerAnuncio(linea) is not { } anuncio) continue;
            anunciado = true;
            alAnunciar(anuncio);
        }
        return texto.ToString();
    }

    private static void BorrarPdf(string pdf)
    {
        try
        {
            File.Delete(pdf);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Lo tiene abierto otro (un antivirus, el Word recién cortado): no tapa el resultado de la conversión.
        }
    }

    private static IEnumerable<string> Lineas(string salida) =>
        salida.Split('\n').Select(linea => linea.Trim().Trim('﻿')).Where(linea => linea.Length > 0);

    private static JsonElement? LeerObjeto(string linea)
    {
        try
        {
            using var documento = JsonDocument.Parse(linea);
            return documento.RootElement.ValueKind == JsonValueKind.Object ? documento.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int? Paginas(JsonElement raiz, string nombre) =>
        raiz.TryGetProperty(nombre, out var valor) && valor.ValueKind == JsonValueKind.Number && valor.TryGetInt32(out var paginas) && paginas >= 1
            ? paginas
            : null;

    private static ConversionPdfException NoSeEntiende(string detalle) =>
        new(FalloConversionPdf.SalidaNoValida, "La conversión a PDF ha terminado sin decir cuántas páginas tiene el documento.", detalle);

    private static string Recortar(string texto) => texto.Length <= 300 ? texto : texto[..300] + "…";

    private ProcessStartInfo Preparar(IEnumerable<string> argumentos, string docx, string pdf)
    {
        var inicio = new ProcessStartInfo(opciones.RutaPowerShell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8SinBom,
            StandardErrorEncoding = Utf8SinBom,
            WorkingDirectory = Path.GetTempPath()
        };
        foreach (var argumento in argumentos) inicio.ArgumentList.Add(argumento);
        // Las rutas, en variables solo de ese proceso: el script las lee como datos, nunca como código.
        inicio.Environment[VariableDocx] = docx;
        inicio.Environment[VariablePdf] = pdf;
        return inicio;
    }

    private TrabajoWindows? CrearTrabajo()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            return TrabajoWindows.Crear();
        }
        catch (Win32Exception error)
        {
            log.LogWarning(error, "No se ha podido crear el Job Object de la conversión a PDF.");
            return null;
        }
    }

    private void MeterEnTrabajo(TrabajoWindows? trabajo, Process proceso)
    {
        if (trabajo is null || !OperatingSystem.IsWindows()) return;
        try
        {
            trabajo.Meter(proceso);
        }
        catch (Win32Exception error)
        {
            // Sigue valiendo Kill(entireProcessTree): solo se pierde la red de seguridad si la API muere.
            log.LogWarning(error, "No se ha podido meter la conversión a PDF en un Job Object.");
        }
    }

    private void Matar(Process proceso)
    {
        try
        {
            proceso.Kill(entireProcessTree: true);
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            log.LogDebug(error, "No se ha podido matar el proceso de la conversión a PDF.");
        }
    }

    private static async Task EsperarFinAsync(Process proceso)
    {
        using var espera = new CancellationTokenSource(EsperaTrasMatar);
        try
        {
            await proceso.WaitForExitAsync(espera.Token);
        }
        catch (OperationCanceledException)
        {
            // Se deja: el trabajo de Windows ya está cerrado.
        }
    }

    // Si algo se quedó con la salida abierta, no se espera para siempre.
    private static async Task<string> LeerConLimiteAsync(Task<string> lectura)
    {
        var terminada = await Task.WhenAny(lectura, Task.Delay(EsperaTrasMatar));
        return terminada == lectura ? await lectura : "";
    }

    private static byte[] LeerScript()
    {
        using var flujo = typeof(ConversorPdfWord).Assembly.GetManifestResourceStream(RecursoScript)
            ?? throw new InvalidOperationException($"No está embebido {RecursoScript}.");
        using var copia = new MemoryStream();
        flujo.CopyTo(copia);
        return copia.ToArray();
    }
}
