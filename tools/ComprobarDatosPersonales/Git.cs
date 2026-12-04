using System.Diagnostics;
using System.Text;

namespace RadarEmpleo.ComprobarDatosPersonales;

/// <summary>Lanza git (oculto, con argumentos sueltos y un tiempo máximo) y lee lo que escribe, línea a línea.</summary>
public static class Git
{
    public static readonly TimeSpan TiempoMaximo = TimeSpan.FromMinutes(10);

    /// <summary>Las líneas de <c>git <paramref name="orden"/> …</c>, con las rutas sin escapar (core.quotepath).</summary>
    public static IEnumerable<string> Lineas(string repo, string orden, params string[] argumentos)
    {
        var inicio = new ProcessStartInfo("git")
        {
            WorkingDirectory = repo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };
        foreach (var a in (string[])["-c", "core.quotepath=false", orden, .. argumentos]) inicio.ArgumentList.Add(a);
        using var proceso = Lanzar(inicio);
        var errores = new StringBuilder();
        proceso.ErrorDataReceived += (_, e) => { lock (errores) errores.AppendLine(e.Data); };
        proceso.BeginErrorReadLine();
        // Pasado el tiempo máximo se cierra git con todo su árbol, aunque no escriba nada.
        var cortado = false;
        using var temporizador = new Timer(_ => { cortado = true; Cerrar(proceso); }, null, TiempoMaximo, Timeout.InfiniteTimeSpan);
        try
        {
            while (proceso.StandardOutput.ReadLine() is { } linea) yield return linea;
            proceso.WaitForExit();
            if (cortado) throw new ErrorConfiguracion($"git {orden} tarda demasiado: se ha cortado.");
            if (proceso.ExitCode != 0)
                throw new ErrorConfiguracion($"git {orden} ha fallado (código {proceso.ExitCode}): {errores.ToString().Trim()}");
        }
        finally
        {
            Cerrar(proceso);
        }
    }

    private static void Cerrar(Process proceso)
    {
        try { if (!proceso.HasExited) proceso.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { /* ya había terminado */ }
    }

    private static Process Lanzar(ProcessStartInfo inicio)
    {
        try
        {
            return Process.Start(inicio) ?? throw new ErrorConfiguracion("No se ha podido lanzar git.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new ErrorConfiguracion("No se encuentra git: hace falta para los modos «arbol» e «historial».");
        }
    }
}
