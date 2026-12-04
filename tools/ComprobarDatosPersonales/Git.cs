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
        using var git = new Ejecucion(repo, argumentos, sensible, tiempoMaximo, entrada: false);
        var buffer = new char[8192];
        var trozo = new StringBuilder();
        int leidos;
        while ((leidos = git.Proceso.StandardOutput.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (var i = 0; i < leidos; i++)
            {
                if (buffer[i] != separador) { trozo.Append(buffer[i]); continue; }
                yield return trozo.ToString();
                trozo.Clear();
            }
        }
        if (trozo.Length > 0) yield return trozo.ToString();
        git.Comprobar();
    }

    /// <summary>
    /// El contenido de cada blob de <paramref name="objetos"/> con <c>git cat-file --batch</c>, en bytes (también los
    /// binarios). Los que no son blobs no salen; los de más de <paramref name="tope"/> salen sin contenido (null).
    /// </summary>
    public static IEnumerable<(string Objeto, byte[]? Contenido)> Blobs(string repo, IReadOnlyList<string> objetos, long tope,
        Func<string, bool>? sensible = null)
    {
        using var git = new Ejecucion(repo, ["cat-file", "--batch"], sensible, null, entrada: true);
        var escritor = Task.Run(() =>
        {
            try
            {
                foreach (var o in objetos) git.Proceso.StandardInput.Write(o + "\n");
                git.Proceso.StandardInput.Close();
            }
            catch (IOException) { /* git se ha cerrado: el error sale al comprobarlo */ }
        });
        var salida = git.Proceso.StandardOutput.BaseStream;
        while (LineaBytes(salida) is { } cabecera)
        {
            // «<objeto> <tipo> <tamaño>», o «<objeto> missing».
            var partes = cabecera.Split(' ');
            if (partes.Length < 3 || !long.TryParse(partes[2], out var tamano)) continue;
            if (partes[1] != "blob" || tamano > tope)
            {
                Saltar(salida, tamano + 1);
                if (partes[1] == "blob") yield return (partes[0], null);
                continue;
            }
            var contenido = new byte[tamano];
            if (!LeerEntero(salida, contenido))
            {
                // git se ha cerrado a medias: si lo ha cortado el tiempo máximo o ha fallado, ese es el error.
                git.Comprobar();
                throw new ErrorConfiguracion("git cat-file --batch se ha cerrado a medias.");
            }
            salida.ReadByte();
            yield return (partes[0], contenido);
        }
        escritor.Wait();
        git.Comprobar();
    }

    private static bool LeerEntero(Stream flujo, byte[] destino)
    {
        try
        {
            flujo.ReadExactly(destino);
            return true;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
    }

    private static string? LineaBytes(Stream flujo)
    {
        var bytes = new List<byte>();
        int b;
        while ((b = flujo.ReadByte()) >= 0 && b != '\n') bytes.Add((byte)b);
        return b < 0 && bytes.Count == 0 ? null : Encoding.UTF8.GetString([.. bytes]);
    }

    private static void Saltar(Stream flujo, long cuantos)
    {
        var buffer = new byte[81920];
        while (cuantos > 0 && flujo.Read(buffer, 0, (int)Math.Min(buffer.Length, cuantos)) is var leidos and > 0) cuantos -= leidos;
    }

    /// <summary>Un git en marcha: oculto, con su stderr guardado (y tapado) y cerrado con su árbol pasado el tiempo máximo.</summary>
    private sealed class Ejecucion : IDisposable
    {
        private readonly StringBuilder _errores = new();
        private readonly CancellationTokenSource _corte;
        private readonly CancellationTokenRegistration _registro;
        private readonly string _orden;

        public Process Proceso { get; }

        public Ejecucion(string repo, IReadOnlyList<string> argumentos, Func<string, bool>? sensible, TimeSpan? tiempoMaximo, bool entrada)
        {
            var inicio = new ProcessStartInfo("git")
            {
                WorkingDirectory = repo,
                RedirectStandardInput = entrada,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardInputEncoding = entrada ? new UTF8Encoding(false) : null,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };
            foreach (var a in (string[])["-c", "core.quotepath=false", .. argumentos]) inicio.ArgumentList.Add(a);
            _orden = Orden(argumentos);
            Proceso = Lanzar(inicio);
            Proceso.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is { } l) lock (_errores) _errores.AppendLine(sensible?.Invoke(l) == true ? LineaTapada : l);
            };
            Proceso.BeginErrorReadLine();
            // Pasado el tiempo máximo se cierra git con todo su árbol, aunque no escriba nada.
            _corte = new CancellationTokenSource(tiempoMaximo ?? TiempoMaximo);
            _registro = _corte.Token.Register(() => Cerrar(Proceso));
        }

        /// <summary>Cuando ya se ha leído toda la salida: error si se ha cortado o si git ha fallado.</summary>
        public void Comprobar()
        {
            Proceso.WaitForExit();
            if (_corte.IsCancellationRequested) throw new ErrorConfiguracion($"git {_orden} tarda demasiado: se ha cortado.");
            if (Proceso.ExitCode != 0)
                lock (_errores) throw new ErrorConfiguracion($"git {_orden} ha fallado (código {Proceso.ExitCode}): {_errores.ToString().Trim()}");
        }

        public void Dispose()
        {
            Cerrar(Proceso);
            _registro.Dispose();
            _corte.Dispose();
            Proceso.Dispose();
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
