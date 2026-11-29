using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Domain;
using RadarEmpleo.EvaluacionEncaje;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;

// EvaluacionEncaje: mide cuánto acierta AnalizarEncaje con las 20 ofertas inventadas de datos-ejemplo/encaje contra
// perfil-ejemplo.md (decisiones 5 y 8 de la F7b). Usa el prompt real (PromptAnalizarEncaje.Montar), los argumentos reales
// (ConstructorArgumentos) y el EjecutorClaudeCli: gasta del cupo. Por eso solo arranca con «--confirmo-gasto» y
// «--tope-usd <n>», y no lanza una oferta más si con su presupuesto (0,50) y un margen (0,25) pasaría del tope. Las reglas
// puras (opciones, tope, carpeta, hash y validación del conjunto) están en ConsolaEvaluacion, y el bucle con el resumen en
// BucleEvaluacion, los dos con sus tests.

const string Uso = """
    Evaluación del encaje: lanza claude de verdad con 20 ofertas inventadas y gasta del cupo.
    No hago nada sin las dos opciones obligatorias:
      --confirmo-gasto       confirmas que sabes que gasta (cada oferta, hasta 0,50 USD)
      --tope-usd <n>         gasto máximo de toda la evaluación, entre 0,75 y 10 (por ejemplo, 5);
                             cada oferta reserva 0,75: su presupuesto y un margen por si Claude se pasa
    Opcionales:
      --salida <carpeta>     dónde escribir el resumen: siempre en una subcarpeta nueva con la fecha
                             (por defecto, bajo %TEMP%)
      --ruta-claude <ruta>   claude.exe (por defecto, el que instala npm)
      --falso                sin claude: el ejecutor falso responde «Medio» y 0,20 USD (para probar la consola)
    Sale con 0 si acaba (o la corta el tope), 1 o 2 si no lanza nada (2 también sin claude.exe), 3 si se corta por un error y 130 con Ctrl+C.
    """;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
var definicion = DefinicionesTareas.AnalizarEncaje;
var leidas = ConsolaEvaluacion.LeerOpciones(args, definicion.PresupuestoUsd);
if (leidas.Opciones is not { } opciones) return Salir(leidas.Error!, leidas.Codigo);
var tope = opciones.Tope;

// Todo lo que puede estar mal en el conjunto se mira aquí, antes de gastar nada.
var conjunto = Path.Combine(AppContext.BaseDirectory, "datos-ejemplo", "encaje");
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(allowIntegerValues: false) } };
string perfil;
List<CasoConjunto> casos;
try
{
    perfil = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "datos-ejemplo", "perfil-ejemplo.md"));
    var leido = JsonSerializer.Deserialize<Conjunto>(File.ReadAllText(Path.Combine(conjunto, "esperado.json")), json);
    if (ConsolaEvaluacion.ErrorDelConjunto(leido, id => File.Exists(Path.Combine(conjunto, id + ".md"))) is { } error)
        return Salir(error + " No he lanzado nada.", 2);
    casos = leido!.Ofertas;
}
catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
{
    return Salir($"No puedo leer el conjunto de datos-ejemplo ({e.Message}). No he lanzado nada.", 2);
}

var salida = ConsolaEvaluacion.CarpetaSalida(opciones.Salida, Path.Combine(Path.GetTempPath(), "RadarEmpleo-evaluacion-encaje"), DateTime.UtcNow);
Directory.CreateDirectory(salida);

var reloj = new RelojSistema();
IEjecutorClaude ejecutor;
if (opciones.Falso)
{
    var falso = new EjecutorClaudeFalso(reloj);
    falso.Programar(definicion.Tarea, new RespuestaFalsa(CosteUsd: 0.20m,
        Salida: JsonSerializer.SerializeToElement(new { encaje = "Medio", pega = "Respuesta del ejecutor falso.", analisis = "", resumen = "" })));
    ejecutor = falso;
}
else
{
    // La misma ruta por defecto que la API (RutasClaude); sin %APPDATA%, hay que dar --ruta-claude.
    string rutaClaude;
    try
    {
        rutaClaude = RutasClaude.Efectiva(opciones.RutaClaude);
    }
    catch (InvalidOperationException e)
    {
        return Salir(e.Message + " No he lanzado nada.", 2);
    }
    ejecutor = new EjecutorClaudeCli(new OpcionesEjecutor(rutaClaude, [], salida, tope, ""), reloj, NullLogger<EjecutorClaudeCli>.Instance);
}

// Ctrl+C corta la oferta en curso (el ejecutor mata el árbol de procesos), escribe el resumen de lo hecho y sale con 130.
using var corte = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; corte.Cancel(); };

var entrada = new EntradaEvaluacion(definicion, casos,
    caso => PromptAnalizarEncaje.Montar(new DatosAnalisisEncaje(caso.Empresa, caso.Puesto, null, caso.Ubicacion, caso.Modalidad,
        File.ReadAllText(Path.Combine(conjunto, caso.Id + ".md")), perfil)),
    salida, tope, ConsolaEvaluacion.HashPrompt(Prompts.Plantilla(definicion)), json);
return await BucleEvaluacion.EjecutarAsync(entrada, ejecutor, reloj, Console.Out, Console.Error, corte.Token);

static int Salir(string mensaje, int codigo)
{
    Console.Error.WriteLine(mensaje);
    Console.Error.WriteLine(Uso);
    return codigo;
}
