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

/// <summary>
/// Pasa un .docx a PDF con Word, solo en Windows: lanza <c>powershell.exe -NoProfile -NonInteractive -File</c> con el
/// script embebido <c>scripts/convertir-pdf.ps1</c>, sin ventana, con los argumentos uno a uno
/// (<see cref="ProcessStartInfo.ArgumentList"/>) y con un tope de tiempo. El script crea un Word nuevo y oculto, con las
/// macros apagadas, abre el documento en solo lectura y solo cierra lo suyo.
/// <para>
/// <b>El Word no es hijo de PowerShell</b> (lo arranca COM): ni <see cref="Process.Kill(bool)"/> ni el
/// <see cref="TrabajoWindows"/> lo alcanzan. Por eso el script anuncia en su salida el pid y la hora de inicio del
/// <c>WINWORD.EXE</c> que ha creado, y si la conversión se corta (tope o cancelación) se mata ese proceso y ningún otro:
/// solo si sigue teniendo ese pid, ese nombre y esa hora de inicio (<see cref="MatarWordAnunciado"/>).
/// </para>
/// Las conversiones van de una en una: dos Word nuevos a la vez no dejarían saber cuál es el de cada una.
/// </summary>
public sealed class ConversorPdfWord(OpcionesConversorPdf opciones, ILogger<ConversorPdfWord> log) : IConversorPdf
{
    private const string RecursoScript = "scripts/convertir-pdf.ps1";
    private const string NombreScript = "convertir-pdf.ps1";
    private static readonly UTF8Encoding Utf8SinBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly TimeSpan EsperaTrasMatar = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MargenInicio = TimeSpan.FromSeconds(1);
    private static readonly Lazy<byte[]> BytesScript = new(LeerScript);

    private readonly SemaphoreSlim _turno = new(1, 1);

    /// <summary>El script embebido, tal cual se escribe en el disco para lanzarlo.</summary>
    public static string Script => Encoding.ASCII.GetString(BytesScript.Value);

    /// <summary>Los argumentos de <c>powershell.exe</c>, uno a uno. Las rutas van como valores de <c>-Docx</c> y <c>-Pdf</c>: nunca como código.</summary>
    public static IReadOnlyList<string> Argumentos(string rutaScript, string rutaDocx, string rutaPdf) =>
        ["-NoProfile", "-NonInteractive", "-File", rutaScript, "-Docx", rutaDocx, "-Pdf", rutaPdf];

    public async Task<ResultadoConversionPdf> ConvertirAsync(string rutaDocx, string rutaPdf, CancellationToken cancelacion)
    {
        var (docx, pdf) = ReglasConversionPdf.Validar(rutaDocx, rutaPdf);
        if (!File.Exists(opciones.RutaPowerShell))
            throw new ConversionPdfException(FalloConversionPdf.NoDisponible,
                "En este equipo no se puede pasar el documento a PDF: hace falta Windows con Word.");

        await _turno.WaitAsync(cancelacion);
        // El script, en una carpeta nueva para esta conversión: se borra al acabar.
        var carpetaScript = Path.Combine(Path.GetTempPath(), $"radar-pdf-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(carpetaScript);
            var script = Path.Combine(carpetaScript, NombreScript);
            await File.WriteAllBytesAsync(script, BytesScript.Value, cancelacion);
            return await LanzarAsync(Argumentos(script, docx, pdf), pdf, cancelacion);
        }
        catch
        {
            // El PDF no existía al empezar (Validar): lo que haya ahora es de esta conversión, a medias o sin contar.
            BorrarSiSePuede(() => File.Delete(pdf));
            throw;
        }
        finally
        {
            BorrarSiSePuede(() => Directory.Delete(carpetaScript, recursive: true));
            _turno.Release();
        }
    }

    private async Task<ResultadoConversionPdf> LanzarAsync(IReadOnlyList<string> argumentos, string pdf, CancellationToken cancelacion)
    {
        using var proceso = new Process { StartInfo = Preparar(opciones.ArgumentosPrevios.Concat(argumentos)) };
        using var trabajo = CrearTrabajo();
        try
        {
            proceso.Start();
        }
        catch (Win32Exception error)
        {
            throw new ConversionPdfException(FalloConversionPdf.NoDisponible, "No se ha podido lanzar la conversión a PDF.", error.Message);
        }

        MeterEnTrabajo(trabajo, proceso);
        // Sin entrada: nada puede quedarse esperando a que alguien escriba.
        proceso.StandardInput.Close();
        var salida = proceso.StandardOutput.ReadToEndAsync(CancellationToken.None);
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
            if (LeerAnuncio(await LeerConLimiteAsync(salida)) is { } anuncio)
            {
                if (MatarWordAnunciado(anuncio, opciones.NombreProcesoWord))
                    log.LogWarning("Conversión a PDF cortada: se ha cerrado el Word oculto que había creado (pid {Pid}).", anuncio.Pid);
            }
            else
            {
                log.LogWarning("Conversión a PDF cortada sin saber qué Word había creado: no se cierra ninguno.");
            }
            cancelacion.ThrowIfCancellationRequested();
            throw new ConversionPdfException(FalloConversionPdf.TiempoAgotado,
                $"Word no ha terminado de pasar el documento a PDF en {opciones.TiempoMaximo.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)} segundos.");
        }

        var textoSalida = await LeerConLimiteAsync(salida);
        var textoError = await LeerConLimiteAsync(errores);
        try
        {
            var resultado = Interpretar(textoSalida, proceso.ExitCode);
            if (!File.Exists(pdf) || new FileInfo(pdf).Length == 0)
                throw new ConversionPdfException(FalloConversionPdf.SalidaNoValida, "La conversión ha terminado sin dejar el PDF.");
            return resultado;
        }
        catch (ConversionPdfException error)
        {
            log.LogWarning("Conversión a PDF fallida ({Fallo}): {Detalle} {Errores}", error.Fallo, error.Detalle, Recortar(textoError));
            throw;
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

    /// <summary>
    /// Mata el Word anunciado solo si es el mismo proceso: mismo pid, que se llame <paramref name="nombreProceso"/> y que
    /// haya empezado a la hora anunciada (Windows reutiliza los pid). Lo primero es abrir su manejador: mientras está
    /// abierto, ese pid no puede pasar a otro proceso entre la comprobación y el corte. Devuelve si lo ha matado.
    /// </summary>
    public static bool MatarWordAnunciado(WordAnunciado anuncio, string nombreProceso = "WINWORD")
    {
        try
        {
            using var word = Process.GetProcessById(anuncio.Pid);
            _ = word.SafeHandle;
            if (word.HasExited) return false;
            if (!string.Equals(word.ProcessName, nombreProceso, StringComparison.OrdinalIgnoreCase)) return false;
            if ((word.StartTime.ToUniversalTime() - anuncio.InicioUtc).Duration() > MargenInicio) return false;
            word.Kill();
            return true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Ya no existe o Windows no deja abrirlo: no es algo que se pueda (ni se deba) matar.
            return false;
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

    private ProcessStartInfo Preparar(IEnumerable<string> argumentos)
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

    private static void BorrarSiSePuede(Action borrar)
    {
        try
        {
            borrar();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Lo tiene abierto otro (un antivirus, el Word recién cortado): no tapa el resultado de la conversión.
        }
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
