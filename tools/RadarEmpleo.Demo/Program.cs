using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Data;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Demo;

// RadarEmpleo.Demo: deja en una carpeta nueva la Curriculum de la demo y su BD (radar-demo.db), con el mismo
// PreparadorCarpetaDemo y el mismo SembradorDemo que la API en modo Demo, para pasarles el comprobador de datos personales
// (scripts/regenerar-datos-demo.ps1). La carpeta tiene que ser nueva o estar vacía, sin enlaces y fuera de cualquier
// repositorio git y de las carpetas de Eduardo (SalidaDemo): así nunca escribe en datos-ejemplo, en la carpeta Curriculum
// de verdad ni en la BD real.

const string Uso = """
    Uso: RadarEmpleo.Demo generar --salida <carpeta>
      <carpeta>  nueva o vacía, sin enlaces y fuera de cualquier repositorio git (y, en el perfil, solo en el temporal).
                 Deja en ella Curriculum (la carpeta de la demo) y radar-demo.db.
    Sale con 0 si la genera, 1 si la carpeta no vale y 2 si no se entiende la orden.
    """;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
if (args is not ["generar", "--salida", var texto] || string.IsNullOrWhiteSpace(texto))
    return Salir("No se entiende la orden: no se ha generado nada.", 2);
var salida = Path.GetFullPath(texto);
if (SalidaDemo.Error(salida) is { } error) return Salir(error + " No se ha generado nada.", 1);

Directory.CreateDirectory(salida);
var rutaBd = Path.Combine(salida, "radar-demo.db");
var bd = new DbContextOptionsBuilder<AppDbContext>()
    .UseSqlite(new SqliteConnectionStringBuilder { DataSource = rutaBd }.ToString())
    .Options;
await using (var db = new AppDbContext(bd)) await db.Database.MigrateAsync();
var opciones = new OpcionesDemo(EsDemo: true, Path.Combine(salida, "Curriculum"), OpcionesDemo.DatosEjemploJuntoAlEjecutable, rutaBd);
var contextos = new FabricaContextos(bd);
var reloj = new RelojSistema();
var preparador = new PreparadorCarpetaDemo(opciones);
var exportador = new ExportadorRadarMd(contextos, new RutasCurriculum(preparador.Carpeta), reloj, NullLogger<ExportadorRadarMd>.Instance);
// Sin el radar, la demo generada no es la de la API: que falle (y con ella el CI).
if (!await new SembradorDemo(contextos, reloj, opciones, preparador, exportador).SembrarAsync())
    throw new InvalidOperationException(SembradorDemo.MensajeSinRadar);
// Sin conexiones abiertas: el comprobador lee la BD justo después.
SqliteConnection.ClearAllPools();
Console.WriteLine($"Demo generada en {salida}.");
return 0;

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
