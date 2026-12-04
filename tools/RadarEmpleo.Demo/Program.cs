using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Data;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Demo;

// RadarEmpleo.Demo: deja en una carpeta nueva la Curriculum de la demo y su BD (radar-demo.db), con el mismo
// PreparadorCarpetaDemo y el mismo SembradorDemo que la API en modo Demo, para pasarles el comprobador de datos personales
// (scripts/regenerar-datos-demo.ps1). La carpeta tiene que ser nueva o estar vacía y fuera de cualquier repositorio git: así
// nunca escribe en datos-ejemplo, en la carpeta Curriculum de verdad ni en la BD real.

const string Uso = """
    Uso: RadarEmpleo.Demo generar --salida <carpeta>
      <carpeta>  nueva o vacía, y fuera de cualquier repositorio git.
                 Deja en ella Curriculum (la carpeta de la demo) y radar-demo.db.
    Sale con 0 si la genera, 1 si la carpeta no vale y 2 si no se entiende la orden.
    """;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
if (args is not ["generar", "--salida", var texto] || string.IsNullOrWhiteSpace(texto))
    return Salir("No se entiende la orden: no se ha generado nada.", 2);
var salida = Path.GetFullPath(texto);
if (ErrorDeLaSalida(salida) is { } error) return Salir(error + " No se ha generado nada.", 1);

Directory.CreateDirectory(salida);
var rutaBd = Path.Combine(salida, "radar-demo.db");
var bd = new DbContextOptionsBuilder<AppDbContext>()
    .UseSqlite(new SqliteConnectionStringBuilder { DataSource = rutaBd }.ToString())
    .Options;
await using (var db = new AppDbContext(bd)) await db.Database.MigrateAsync();
var opciones = new OpcionesDemo(EsDemo: true, Path.Combine(salida, "Curriculum"), OpcionesDemo.DatosEjemploJuntoAlEjecutable, rutaBd);
await new SembradorDemo(new FabricaContextos(bd), new RelojSistema(), opciones, new PreparadorCarpetaDemo(opciones)).SembrarAsync();
// Sin conexiones abiertas: el comprobador lee la BD justo después.
SqliteConnection.ClearAllPools();
Console.WriteLine($"Demo generada en {salida}.");
return 0;

// Una carpeta que ya tiene algo, o que está dentro de un repositorio (el de RadarEmpleo, con datos-ejemplo), no vale.
static string? ErrorDeLaSalida(string salida)
{
    if (File.Exists(salida)) return "La salida es un archivo: tiene que ser una carpeta nueva o vacía.";
    if (Directory.Exists(salida) && Directory.EnumerateFileSystemEntries(salida).Any()) return "La carpeta de salida no está vacía.";
    for (var carpeta = new DirectoryInfo(salida); carpeta is not null; carpeta = carpeta.Parent)
    {
        if (Directory.Exists(Path.Combine(carpeta.FullName, ".git")) || File.Exists(Path.Combine(carpeta.FullName, ".git")))
            return "La carpeta de salida está dentro de un repositorio git: ponla fuera (por ejemplo, en la carpeta temporal).";
    }
    return null;
}

static int Salir(string mensaje, int codigo)
{
    Console.Error.WriteLine(mensaje);
    Console.Error.WriteLine(Uso);
    return codigo;
}

/// <summary>Los contextos de la BD generada, como los da la API (<see cref="IDbContextFactory{TContext}"/>).</summary>
internal sealed class FabricaContextos(DbContextOptions<AppDbContext> opciones) : IDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext() => new(opciones);
}
