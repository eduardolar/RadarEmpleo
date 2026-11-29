using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Un Job Object de Windows con <c>JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE</c>: al cerrarlo (o si la API muere y
/// Windows cierra su manejador) mata a todos sus procesos, también a los hijos que lancen después de entrar.
/// Es la red de seguridad de <see cref="Process.Kill(bool)"/>.
/// <para>
/// <b>La ventana que queda.</b> <see cref="Process"/> no sabe crear un proceso suspendido (<c>CREATE_SUSPENDED</c>), así que
/// entra en el trabajo ya arrancado: lo que lance entre <c>Start()</c> y <see cref="Meter"/> nace fuera. Para cerrarla
/// casi del todo, <see cref="Meter"/> busca después a los descendientes que ya existan y los mete también. Solo se
/// escapa un nieto cuyo padre haya nacido y muerto en ese instante (ya no se le puede seguir el rastro) o un
/// descendiente que Windows no deje abrir; a esos solo los alcanza <see cref="Process.Kill(bool)"/>, no la muerte de la
/// API. Y si es la API la que muere justo entre <c>Start()</c> y <see cref="Meter"/>, el proceso recién lanzado no ha
/// llegado a entrar y se queda vivo, sin nadie que lo corte (acaba solo, por su presupuesto o al cerrársele la entrada).
/// Cerrarla del todo pide lanzar con <c>CreateProcess</c> a mano (tuberías y comillas de los argumentos incluidas).
/// </para>
/// </summary>
internal sealed class TrabajoWindows : IDisposable
{
    private const int InformacionLimitesExtendida = 9;
    private const uint MatarAlCerrar = 0x2000;

    [StructLayout(LayoutKind.Sequential)]
    private struct LimitesBasicos
    {
        public long LimiteTiempoProceso;
        public long LimiteTiempoTrabajo;
        public uint Opciones;
        public UIntPtr MinimoMemoria;
        public UIntPtr MaximoMemoria;
        public uint LimiteProcesos;
        public UIntPtr Afinidad;
        public uint ClasePrioridad;
        public uint ClasePlanificacion;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ContadoresEntradaSalida
    {
        public ulong Lecturas, Escrituras, Otras, BytesLeidos, BytesEscritos, BytesOtros;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LimitesExtendidos
    {
        public LimitesBasicos Basicos;
        public ContadoresEntradaSalida EntradaSalida;
        public UIntPtr LimiteMemoriaProceso;
        public UIntPtr LimiteMemoriaTrabajo;
        public UIntPtr PicoMemoriaProceso;
        public UIntPtr PicoMemoriaTrabajo;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObject(IntPtr seguridad, string? nombre);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(SafeFileHandle trabajo, int clase, ref LimitesExtendidos informacion, uint largo);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle trabajo, IntPtr proceso);

    private const uint InstantaneaDeProcesos = 0x2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct EntradaProceso
    {
        public uint Tamano;
        public uint Uso;
        public uint Pid;
        public UIntPtr Monton;
        public uint Modulo;
        public uint Hilos;
        public uint PidPadre;
        public int Prioridad;
        public uint Opciones;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string Archivo;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle CreateToolhelp32Snapshot(uint opciones, uint pid);

    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(SafeFileHandle instantanea, ref EntradaProceso entrada);

    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(SafeFileHandle instantanea, ref EntradaProceso entrada);

    /// <summary>Vueltas, como mucho, buscando descendientes que hayan nacido fuera del trabajo.</summary>
    private const int MaximoVueltas = 5;

    private readonly SafeFileHandle _manejador;

    private TrabajoWindows(SafeFileHandle manejador) => _manejador = manejador;

    /// <summary>
    /// Crea el trabajo vacío, ya con «matar al cerrar». Se hace ANTES de lanzar el proceso, para que entre
    /// <c>Start()</c> y <see cref="Meter"/> no haya nada más que esa llamada.
    /// </summary>
    /// <exception cref="Win32Exception">Windows no lo ha dejado.</exception>
    [SupportedOSPlatform("windows")]
    public static TrabajoWindows Crear()
    {
        var manejador = CreateJobObject(IntPtr.Zero, null);
        if (manejador.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
        var trabajo = new TrabajoWindows(manejador);
        try
        {
            var limites = new LimitesExtendidos { Basicos = new LimitesBasicos { Opciones = MatarAlCerrar } };
            if (!SetInformationJobObject(manejador, InformacionLimitesExtendida, ref limites, (uint)Marshal.SizeOf<LimitesExtendidos>()))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            return trabajo;
        }
        catch
        {
            trabajo.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Mete al proceso (y, desde ahí, a todo lo que lance) y después a los descendientes que ya tuviera: los que
    /// lanzó antes de entrar habrían quedado fuera.
    /// </summary>
    /// <exception cref="Win32Exception">Windows no ha dejado meter al proceso.</exception>
    [SupportedOSPlatform("windows")]
    public void Meter(Process proceso)
    {
        if (!AssignProcessToJobObject(_manejador, proceso.Handle))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        MeterDescendientes(proceso);
    }

    /// <summary>Crea el trabajo y mete en él al proceso: <see cref="Crear"/> y <see cref="Meter"/>.</summary>
    /// <exception cref="Win32Exception">Windows no lo ha dejado.</exception>
    [SupportedOSPlatform("windows")]
    public static TrabajoWindows Para(Process proceso)
    {
        var trabajo = Crear();
        try
        {
            trabajo.Meter(proceso);
            return trabajo;
        }
        catch
        {
            trabajo.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Lo mejor que se puede: recorre los procesos de la máquina y mete a los que cuelgan del proceso (hijos, nietos…).
    /// Un hijo es de verdad suyo si nació después que su padre (Windows reutiliza los números); las horas, en UTC, para
    /// que un cambio de hora entre medias no descarte a un hijo ni admita a un extraño. Cada uno que entra
    /// puede haber lanzado a otros mientras tanto: se repite hasta que no aparece ninguno nuevo. Nada de esto lanza:
    /// el proceso principal ya está dentro.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private void MeterDescendientes(Process raiz)
    {
        try
        {
            var dentro = new Dictionary<uint, DateTime> { [(uint)raiz.Id] = raiz.StartTime.ToUniversalTime() };
            for (var vuelta = 0; vuelta < MaximoVueltas; vuelta++)
            {
                var nuevos = false;
                foreach (var (pid, pidPadre) in ProcesosConPadre())
                {
                    if (dentro.ContainsKey(pid) || !dentro.TryGetValue(pidPadre, out var inicioPadre)) continue;
                    try
                    {
                        using var hijo = Process.GetProcessById((int)pid);
                        var inicio = hijo.StartTime.ToUniversalTime();
                        if (inicio < inicioPadre) continue;
                        // Si ya estaba dentro (nació después de entrar su padre), Windows lo da por bueno o lo rechaza: da igual.
                        AssignProcessToJobObject(_manejador, hijo.Handle);
                        dentro[pid] = inicio;
                        nuevos = true;
                    }
                    catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
                    {
                        // Ya ha terminado o no se deja abrir.
                    }
                }
                if (!nuevos) return;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            // El proceso ha terminado entre medias o no hay instantánea: se queda con lo que ya está dentro.
        }
    }

    [SupportedOSPlatform("windows")]
    private static List<(uint Pid, uint PidPadre)> ProcesosConPadre()
    {
        using var instantanea = CreateToolhelp32Snapshot(InstantaneaDeProcesos, 0);
        if (instantanea.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
        var procesos = new List<(uint, uint)>();
        var entrada = new EntradaProceso { Tamano = (uint)Marshal.SizeOf<EntradaProceso>() };
        for (var hay = Process32First(instantanea, ref entrada); hay; hay = Process32Next(instantanea, ref entrada))
            procesos.Add((entrada.Pid, entrada.PidPadre));
        return procesos;
    }

    /// <summary>Cierra el trabajo: Windows mata a lo que quede dentro.</summary>
    public void Dispose() => _manejador.Dispose();
}
