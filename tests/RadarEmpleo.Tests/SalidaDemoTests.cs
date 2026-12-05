using System.Diagnostics;
using RadarEmpleo.Services.Demo;

namespace RadarEmpleo.Tests;

/// <summary>
/// Dónde puede dejar la consola <c>tools/RadarEmpleo.Demo</c> la demo (<see cref="SalidaDemo"/>): solo en una carpeta nueva
/// o vacía, sin enlaces y fuera de cualquier repositorio git. Todo en una carpeta temporal.
/// </summary>
public sealed class SalidaDemoTests : IDisposable
{
    private readonly string _raiz = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"radar-salida-{Guid.NewGuid():N}")).FullName;

    [Fact]
    public void UnaCarpetaNuevaOVacia_Vale()
    {
        Assert.Null(SalidaDemo.Error(Path.Combine(_raiz, "nueva")));
        Assert.Null(SalidaDemo.Error(Directory.CreateDirectory(Path.Combine(_raiz, "vacia")).FullName));
    }

    [Fact]
    public void UnaCarpetaConAlgo_UnArchivoOUnRepositorio_NoValen()
    {
        var llena = Directory.CreateDirectory(Path.Combine(_raiz, "llena")).FullName;
        File.WriteAllText(Path.Combine(llena, "algo.txt"), "algo");
        var archivo = Path.Combine(_raiz, "archivo.txt");
        File.WriteAllText(archivo, "algo");
        var repositorio = Directory.CreateDirectory(Path.Combine(_raiz, "repo", ".git")).Parent!.FullName;

        Assert.Equal((SalidaDemo.MensajeNoVacia, SalidaDemo.MensajeArchivo, SalidaDemo.MensajeRepositorio),
            (SalidaDemo.Error(llena), SalidaDemo.Error(archivo), SalidaDemo.Error(Path.Combine(repositorio, "salida"))));
        Assert.Equal(["algo.txt"], Directory.GetFileSystemEntries(llena).Select(Path.GetFileName));
        Assert.False(Directory.Exists(Path.Combine(repositorio, "salida")));
    }

    /// <summary>Un enlace simbólico hacia un repositorio: la salida, o una carpeta por encima, no puede ser un enlace.</summary>
    [FactConEnlacesSimbolicos]
    public void UnEnlaceSimbolicoHaciaUnRepositorio_NoVale()
    {
        var repositorio = Directory.CreateDirectory(Path.Combine(_raiz, "repo", ".git")).Parent!.FullName;
        var enlace = Path.Combine(_raiz, "enlace");
        Directory.CreateSymbolicLink(enlace, repositorio);
        try
        {
            Assert.Equal((SalidaDemo.MensajeEnlace, SalidaDemo.MensajeEnlace),
                (SalidaDemo.Error(enlace), SalidaDemo.Error(Path.Combine(enlace, "salida"))));
        }
        finally
        {
            Directory.Delete(enlace);
        }
    }

    [FactSoloWindows("las junctions son de Windows")]
    public void UnaJunctionHaciaUnRepositorio_NoVale()
    {
        var repositorio = Directory.CreateDirectory(Path.Combine(_raiz, "repo", ".git")).Parent!.FullName;
        var junction = Path.Combine(_raiz, "junction");
        CrearJunction(junction, repositorio);
        try
        {
            Assert.Equal((SalidaDemo.MensajeEnlace, SalidaDemo.MensajeEnlace),
                (SalidaDemo.Error(junction), SalidaDemo.Error(Path.Combine(junction, "salida"))));
            Assert.False(Directory.Exists(Path.Combine(repositorio, "salida")));
        }
        finally
        {
            // rmdir: quita la junction sin entrar en ella.
            Directory.Delete(junction);
        }
    }

    /// <summary><c>mklink /J</c>, oculto y con su tiempo máximo.</summary>
    private static void CrearJunction(string junction, string destino)
    {
        var inicio = new ProcessStartInfo("cmd.exe") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
        foreach (var argumento in new[] { "/c", "mklink", "/J", junction, destino }) inicio.ArgumentList.Add(argumento);
        using var proceso = Process.Start(inicio)!;
        try
        {
            Assert.True(proceso.WaitForExit(TimeSpan.FromSeconds(30)));
            Assert.Equal(0, proceso.ExitCode);
        }
        finally
        {
            if (!proceso.HasExited) proceso.Kill(entireProcessTree: true);
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_raiz, recursive: true); } catch (IOException) { /* temporal: ya lo limpiará el sistema */ }
    }
}
