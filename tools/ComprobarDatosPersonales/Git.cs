using System.Diagnostics;
using System.Text;

namespace RadarEmpleo.ComprobarDatosPersonales;

/// <summary>Lanza git (oculto, con argumentos sueltos y un tiempo máximo) y lee lo que escribe, trozo a trozo.</summary>
public static class Git
{
    public static readonly TimeSpan TiempoMaximo = TimeSpan.FromMinutes(10);

    public const string LineaTapada = "(línea tapada: puede llevar un dato personal)";

    /// <summary>
    /// Los trozos de <c>git -c core.quotepath=false <paramref name="argumentos"/></c>, partidos solo por
    /// <paramref name="separador"/> (un «\r» suelto no parte). Si git falla, el error lleva lo que ha escrito en stderr,
    /// salvo las líneas en las que <paramref name="sensible"/> vea un dato.
    /// </summary>
    public static IEnumerable<string> Lineas(string repo, IReadOnlyList<string> argumentos, char separador = '\n',
        Func<string, bool>? sensible = null, TimeSpan? tiempoMaximo = null)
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
        foreach (var a in (string[])["-c", "core.quotepath=false", .. argumentos]) inicio.ArgumentList.Add(a);
        var orden = Orden(argumentos);
        using var proceso = Lanzar(inicio);
        var errores = new StringBuilder();
        proceso.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is { } l) lock (errores) errores.AppendLine(sensible?.Invoke(l) == true ? LineaTapada : l);
        };
        proceso.BeginErrorReadLine();
        // Pasado el tiempo máximo se cierra git con todo su árbol, aunque no escriba nada.
        using var corte = new CancellationTokenSource(tiempoMaximo ?? TiempoMaximo);
        using var registro = corte.Token.Register(() => Cerrar(proceso));
        try
        {
            var buffer = new char[8192];
            var trozo = new StringBuilder();
            int leidos;
            while ((leidos = proceso.StandardOutput.Read(buffer, 0, buffer.Length)) > 0)
            {
                for (var i = 0; i < leidos; i++)
                {
                    if (buffer[i] != separador) { trozo.Append(buffer[i]); continue; }
                    yield return trozo.ToString();
                    trozo.Clear();
                }
            }
            if (trozo.Length > 0) yield return trozo.ToString();
            proceso.WaitForExit();
            if (corte.IsCancellationRequested) throw new ErrorConfiguracion($"git {orden} tarda demasiado: se ha cortado.");
            if (proceso.ExitCode != 0)
                lock (errores) throw new ErrorConfiguracion($"git {orden} ha fallado (código {proceso.ExitCode}): {errores.ToString().Trim()}");
        }
        finally
        {
            Cerrar(proceso);
        }
    }

    // La orden de git, saltando los «-c clave=valor».
    private static string Orden(IReadOnlyList<string> argumentos)
    {
        var i = 0;
        while (i < argumentos.Count - 1 && argumentos[i] == "-c") i += 2;
        return i < argumentos.Count ? argumentos[i] : "";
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
