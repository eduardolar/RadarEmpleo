using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Services.Agentes;

/// <summary>Lo que da <see cref="BloqueoCompartido.Intentar"/>: el bloqueo cogido (se suelta con Dispose) o quién lo tiene.</summary>
public sealed class ResultadoBloqueo : IDisposable
{
    private static readonly TimeSpan PausaBorrado = TimeSpan.FromMilliseconds(100);
    private const int IntentosBorrado = 5;

    private readonly FileStream? _flujo;
    private readonly string? _ruta;
    private readonly Action? _alSoltar;

    private ResultadoBloqueo(FileStream? flujo, string? ruta, string? ocupadoPor, Action? alSoltar = null)
    {
        _flujo = flujo;
        _ruta = ruta;
        OcupadoPor = ocupadoPor;
        _alSoltar = alSoltar;
    }

    internal static ResultadoBloqueo Tomado(FileStream flujo, string ruta, Action? alSoltar = null) => new(flujo, ruta, null, alSoltar);
    internal static ResultadoBloqueo Ocupado(string quien) => new(null, null, quien);

    public bool Cogido => _flujo is not null;

    /// <summary>Quién lo tiene, para enseñarlo («la tarea de los lunes»); null si se ha cogido.</summary>
    public string? OcupadoPor { get; }

    /// <summary>
    /// Suelta el bloqueo: cierra el archivo y lo borra, con unos reintentos (un antivirus u otro programa leyéndolo justo
    /// entonces sin compartir el borrado). Si aun así se queda, lleva el pid de la API y la ejecución, y el siguiente lo
    /// da por caducado (<see cref="BloqueoEjecucion.EstaCaducado"/>). No se usa <c>DeleteOnClose</c> porque obligaría a
    /// todo el que lo lea a compartir el borrado: <c>_rastreo_semanal.ps1</c> sí lo comparte
    /// (<c>FileShare.ReadWrite | FileShare.Delete</c>), pero una sesión de <c>/empleo</c> o un editor que lo abran, no.
    /// </summary>
    public void Dispose()
    {
        if (_flujo is null) return;
        _flujo.Dispose();
        // Ya no es de nadie aunque el archivo no se deje borrar: así el guardado del perfil lo puede dar por caducado.
        _alSoltar?.Invoke();
        for (var intento = 1; ; intento++)
        {
            try
            {
                File.Delete(_ruta!);
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && intento < IntentosBorrado)
            {
                Thread.Sleep(PausaBorrado);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return;
            }
        }
    }
}

/// <summary>
/// El archivo de bloqueo compartido <c>Curriculum\radar\.en-curso</c> (apartado 4.6 del plan de la F7): impide que
/// la app lance Claude a la vez que la tarea de los lunes o <c>/empleo</c>. Se crea con <see cref="FileMode.CreateNew"/>
/// (atómico) y se mantiene abierto mientras dura la ejecución. Uno caducado (<see cref="BloqueoEjecucion.EstaCaducado"/>)
/// se borra y se vuelve a intentar una vez. Todo lo raro (no se puede leer ni crear, o en su sitio hay una carpeta)
/// cuenta como ocupado: la ejecución espera y, si sigue así una hora, falla con su mensaje.
/// </summary>
public sealed class BloqueoCompartido
{
    public const string NombreArchivo = ".en-curso";

    private static readonly UTF8Encoding Utf8SinBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly RutasCurriculum _rutas;
    private readonly ILogger<BloqueoCompartido> _log;
    private readonly Func<int, DateTime?> _inicioDelProceso;
    private readonly int _pidPropio;
    private readonly Action<string>? _alBorrarCaducado;

    /// <summary>
    /// Las ejecuciones de ESTE PROCESO que tienen ahora el bloqueo abierto, por la ruta del archivo. Es de todo el proceso
    /// (estática) y no de esta instancia, porque la regla del pid propio habla del proceso: aunque el escritor del perfil y
    /// el procesador tuvieran cada uno su <see cref="BloqueoCompartido"/>, los dos ven lo mismo. Va con la ruta para que dos
    /// carpetas Curriculum distintas (los tests en paralelo) no se mezclen. Solo la consulta el guardado del perfil, para
    /// no esperar por el archivo que dejó una ejecución ya terminada que no lo pudo borrar.
    /// </summary>
    private static readonly HashSet<(string Ruta, int Ejecucion)> EjecucionesConBloqueoAbierto = new(ComparadorEjecuciones.Instancia);
    private static readonly Lock CerrojoEjecuciones = new();

    /// <summary>Compara la ruta como el sistema (sin mayúsculas en Windows) y el id tal cual.</summary>
    private sealed class ComparadorEjecuciones : IEqualityComparer<(string Ruta, int Ejecucion)>
    {
        public static readonly ComparadorEjecuciones Instancia = new();
        private static readonly StringComparer Rutas = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        public bool Equals((string Ruta, int Ejecucion) x, (string Ruta, int Ejecucion) y) =>
            x.Ejecucion == y.Ejecucion && Rutas.Equals(x.Ruta, y.Ruta);

        public int GetHashCode((string Ruta, int Ejecucion) clave) => HashCode.Combine(Rutas.GetHashCode(clave.Ruta), clave.Ejecucion);
    }

    /// <summary>El último bloqueo de «otro programa» apuntado en el log: cada uno se apunta una vez, no en cada sondeo.</summary>
    private volatile AvisoOcupado? _ultimoAvisado;

    private sealed record AvisoOcupado(string Quien, int? Pid, DateTime CaducaUtc);

    /// <param name="inicioDelProceso">Hora de inicio (UTC) del proceso con ese pid, o null si no existe. Por defecto, la real.</param>
    /// <param name="pidPropio">El pid de esta API (por defecto, el real).</param>
    /// <param name="alBorrarCaducado">
    /// Se llama con la ruta justo antes de borrar uno que se ha dado por caducado (null: nada). Solo para los tests: así
    /// comprueban la decisión de la regla sin depender de si el sistema deja borrar un archivo abierto.
    /// </param>
    public BloqueoCompartido(RutasCurriculum rutas, ILogger<BloqueoCompartido> log, Func<int, DateTime?>? inicioDelProceso = null,
        int? pidPropio = null, Action<string>? alBorrarCaducado = null)
    {
        _alBorrarCaducado = alBorrarCaducado;
        _rutas = rutas;
        _log = log;
        _inicioDelProceso = inicioDelProceso ?? InicioDelProceso;
        _pidPropio = pidPropio ?? Environment.ProcessId;
    }

    /// <summary>Ruta del archivo, o null si no hay carpeta configurada.</summary>
    public string? Ruta => _rutas.CarpetaRadar is { } radar ? Path.Combine(radar, NombreArchivo) : null;

    /// <summary>Intenta cogerlo con ese contenido.</summary>
    /// <exception cref="ReglaNegocioException">No hay carpeta Curriculum.</exception>
    public ResultadoBloqueo Intentar(BloqueoLeido contenido, DateTime ahoraUtc)
    {
        if (!_rutas.HayCarpeta || Ruta is not { } ruta) throw new ReglaNegocioException(RutasCurriculum.MensajeSinCarpeta);
        try
        {
            Directory.CreateDirectory(_rutas.CarpetaRadar!);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning("No se puede crear la carpeta radar: el bloqueo cuenta como ocupado.");
            return ResultadoBloqueo.Ocupado(BloqueoEjecucion.NombreVisible(null));
        }

        for (var intento = 0; ; intento++)
        {
            if (Crear(ruta, contenido, Apuntar(ruta, contenido.EjecucionId)) is { } tomado) return tomado;
            if (Directory.Exists(ruta))
            {
                _log.LogWarning("En lugar del bloqueo hay una carpeta: cuenta como ocupado.");
                return ResultadoBloqueo.Ocupado(BloqueoEjecucion.NombreVisible(null));
            }

            var (leido, caducado) = Leer(ruta, ahoraUtc, contenido.EjecucionId,
                contenido.Quien == BloqueoEjecucion.QuienRadar && contenido.Tarea == BloqueoEjecucion.TareaGuardarPerfil);
            if (!caducado || intento > 0)
            {
                // Uno que no es de los conocidos se enseña como «otro programa»; lo que dice el archivo, solo aquí.
                if (leido is not null && BloqueoEjecucion.NombreVisible(leido.Quien) == BloqueoEjecucion.NombreOtroPrograma)
                    AvisarOcupado(leido);
                return ResultadoBloqueo.Ocupado(BloqueoEjecucion.NombreVisible(leido?.Quien));
            }
            _log.LogInformation("Bloqueo caducado de {Quien} ({Tarea}, pid {Pid}): se borra.",
                BloqueoEjecucion.NombreSaneado(leido?.Quien), BloqueoEjecucion.NombreSaneado(leido?.Tarea), leido?.Pid);
            if (!Borrar(ruta)) return ResultadoBloqueo.Ocupado(BloqueoEjecucion.NombreVisible(leido?.Quien));
        }
    }

    private void AvisarOcupado(BloqueoLeido leido)
    {
        var aviso = new AvisoOcupado(leido.Quien, leido.Pid, leido.CaducaUtc);
        if (aviso == _ultimoAvisado) return;
        _ultimoAvisado = aviso;
        _log.LogInformation("Bloqueo ocupado por «{Quien}» ({Tarea}, pid {Pid}).",
            BloqueoEjecucion.NombreSaneado(leido.Quien), BloqueoEjecucion.NombreSaneado(leido.Tarea), leido.Pid);
    }

    /// <summary>Al arrancar: borra el bloqueo si es de la app y está caducado (lo dejó una API que se cerró). Devuelve si lo ha borrado.</summary>
    public bool LimpiarPropioCaducado(DateTime ahoraUtc)
    {
        if (!_rutas.HayCarpeta || Ruta is not { } ruta || !File.Exists(ruta)) return false;
        var (leido, caducado) = Leer(ruta, ahoraUtc, ejecucionActual: null);
        if (leido?.Quien != BloqueoEjecucion.QuienRadar || !caducado) return false;
        _log.LogInformation("Bloqueo propio caducado (ejecución {Ejecucion}): se borra al arrancar.", leido.EjecucionId);
        return Borrar(ruta);
    }

    /// <summary>
    /// Hora de inicio (UTC) del proceso con ese pid, o null si no existe. Si existe pero no deja leer su hora, se toma
    /// como vivo (<see cref="DateTime.MinValue"/>); <see cref="BloqueoEjecucion.DuracionMaxima"/> impide que sea eterno.
    /// </summary>
    public static DateTime? InicioDelProceso(int pid)
    {
        try
        {
            using var proceso = Process.GetProcessById(pid);
            return proceso.HasExited ? null : proceso.StartTime.ToUniversalTime();
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return DateTime.MinValue;
        }
    }

    /// <summary>Lo crea con el contenido; null si no se puede (ya existe, está en uso, sin permiso o hay una carpeta).</summary>
    /// <summary>
    /// Lo que se hace al cogerlo y al soltarlo para una ejecución: apuntarla y quitarla de las que lo tienen. Para el
    /// guardado del perfil (sin ejecución), nada.
    /// </summary>
    private static (Action Coger, Action Soltar)? Apuntar(string ruta, int? ejecucionId)
    {
        if (ejecucionId is not { } id) return null;
        var clave = (Path.GetFullPath(ruta), id);
        return (() => { lock (CerrojoEjecuciones) EjecucionesConBloqueoAbierto.Add(clave); },
            () => { lock (CerrojoEjecuciones) EjecucionesConBloqueoAbierto.Remove(clave); });
    }

    private static int[] EjecucionesConBloqueo(string ruta)
    {
        var completa = Path.GetFullPath(ruta);
        lock (CerrojoEjecuciones)
            return [.. EjecucionesConBloqueoAbierto.Where(e => ComparadorEjecuciones.Instancia.Equals(e, (completa, e.Ejecucion))).Select(e => e.Ejecucion)];
    }

    private static ResultadoBloqueo? Crear(string ruta, BloqueoLeido contenido, (Action Coger, Action Soltar)? apunte)
    {
        FileStream flujo;
        try
        {
            flujo = new FileStream(ruta, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        try
        {
            flujo.Write(Utf8SinBom.GetBytes(BloqueoEjecucion.Serializar(contenido)));
            flujo.Flush(flushToDisk: true);
            apunte?.Coger();
            return ResultadoBloqueo.Tomado(flujo, ruta, apunte?.Soltar);
        }
        catch
        {
            ResultadoBloqueo.Tomado(flujo, ruta).Dispose();
            throw;
        }
    }

    /// <param name="preguntaGuardarPerfil">Si lo pide el guardado del perfil: entonces cuentan las ejecuciones que lo tienen abierto.</param>
    private (BloqueoLeido? Leido, bool Caducado) Leer(string ruta, DateTime ahoraUtc, int? ejecucionActual, bool preguntaGuardarPerfil = false)
    {
        string texto;
        DateTime modificado;
        try
        {
            using var flujo = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var lector = new StreamReader(flujo, Utf8SinBom, detectEncodingFromByteOrderMarks: true);
            texto = lector.ReadToEnd();
            modificado = File.GetLastWriteTimeUtc(ruta);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // No se puede leer (o se ha borrado entre medias): ocupado; el siguiente sondeo lo vuelve a mirar.
            return (null, false);
        }

        var leido = BloqueoEjecucion.Leer(texto);
        var caducado = leido is null
            ? BloqueoEjecucion.IlegibleCaducado(modificado, ahoraUtc)
            : BloqueoEjecucion.EstaCaducado(leido, modificado, ahoraUtc, _inicioDelProceso, _pidPropio, ejecucionActual,
                preguntaGuardarPerfil ? EjecucionesConBloqueo(ruta) : null);
        return (leido, caducado);
    }

    private bool Borrar(string ruta)
    {
        _alBorrarCaducado?.Invoke(ruta);
        try
        {
            // Uno caducado de solo lectura (lo dejó así otro programa) también se borra.
            var atributos = File.GetAttributes(ruta);
            if ((atributos & FileAttributes.ReadOnly) != 0) File.SetAttributes(ruta, atributos & ~FileAttributes.ReadOnly);
            File.Delete(ruta);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.LogInformation("No se ha podido borrar el bloqueo caducado: sigue abierto.");
            return false;
        }
    }
}
