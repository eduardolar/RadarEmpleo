using System.Text;
using System.Text.Json;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;

namespace RadarEmpleo.EvaluacionEncaje;

/// <summary>Lo que ha salido con una oferta.</summary>
public sealed record ResultadoOferta(string Id, Encaje Esperado, Encaje? Obtenido, decimal CosteUsd, string? Pega, string? Fallo);

/// <summary>Lo que necesita el bucle: el conjunto ya validado, cómo montar el prompt de cada oferta y dónde escribir.</summary>
/// <param name="Prompt">El prompt de una oferta (lee su archivo: si falla, la evaluación se corta con el resumen escrito).</param>
/// <param name="Salida">La carpeta de esta evaluación (ya creada).</param>
public sealed record EntradaEvaluacion(
    DefinicionTarea Definicion,
    IReadOnlyList<CasoConjunto> Casos,
    Func<CasoConjunto, string> Prompt,
    string Salida,
    decimal Tope,
    string HashPrompt,
    JsonSerializerOptions Json);

/// <summary>
/// El bucle del evaluador del encaje, aparte de <c>Program.cs</c> para probarlo con el ejecutor falso. Lanza las ofertas
/// una a una mientras quepan en el tope y escribe <c>resumen.md</c> y <c>resultados.json</c> después de cada oferta (por si
/// el proceso muere de golpe, como al reiniciar Windows) y, pase lo que pase, al acabar.
/// </summary>
public static class BucleEvaluacion
{
    /// <summary>
    /// Códigos de salida: completa (o cortada por el tope), sin claude.exe (el 2, como cuando falla la ruta en
    /// <c>Program.cs</c>), cortada por un error y cortada con Ctrl+C.
    /// </summary>
    public const int CodigoBien = 0, CodigoNoInstalado = 2, CodigoError = 3, CodigoCtrlC = 130;

    /// <summary>La línea de parada de un resumen que se escribe a mitad: solo se queda si el proceso muere sin acabar.</summary>
    public const string ParadaEnCurso = "Sin terminar: la evaluación seguía en marcha. Si no hay más, se cortó de golpe (sin poder escribir el final) " +
        "y la oferta siguiente puede haber gastado hasta su presupuesto, o algo más, sin que conste aquí.";

    public static async Task<int> EjecutarAsync(EntradaEvaluacion entrada, IEjecutorClaude ejecutor, IClock reloj, TextWriter consola,
        TextWriter errores, CancellationToken corte)
    {
        var definicion = entrada.Definicion;
        var resultados = new List<ResultadoOferta>();
        var gastado = 0m;
        string? version = null;
        string? parada = null;
        string? enCurso = null;
        var enCursoContada = false;
        var codigo = CodigoBien;
        consola.WriteLine($"Evaluando {entrada.Casos.Count} ofertas con tope {entrada.Tope:0.00} USD. Salida: {entrada.Salida}");

        // Pase lo que pase a mitad, el «finally» escribe el resumen de lo ya gastado.
        try
        {
            version = await ejecutor.VersionAsync(corte);
            var argumentos = ConstructorArgumentos.Construir(definicion, Prompts.Esquema(definicion), new ValoresArgumentos(entrada.Salida));
            foreach (var caso in entrada.Casos)
            {
                corte.ThrowIfCancellationRequested();
                if (!ConsolaEvaluacion.CabeOtraOferta(gastado, definicion.PresupuestoUsd, entrada.Tope))
                {
                    parada = $"Cortada por el tope de gasto (cada oferta reserva su presupuesto, {definicion.PresupuestoUsd:0.00}, y un margen de {ConsolaEvaluacion.MargenPorOfertaUsd:0.00} USD).";
                    break;
                }

                // El prompt y la carpeta antes de marcarla en curso: si fallan, la oferta no se ha lanzado ni ha gastado.
                var carpeta = Directory.CreateDirectory(Path.Combine(entrada.Salida, "ejecuciones", caso.Id)).FullName;
                var peticion = new PeticionClaude(definicion.Tarea, argumentos, carpeta, entrada.Prompt(caso), definicion.TiempoMaximo,
                    Path.Combine(entrada.Salida, "logs", caso.Id + ".log"));
                (enCurso, enCursoContada) = (caso.Id, false);
                var respuesta = await ejecutor.EjecutarAsync(peticion, (_, _) => { }, corte);
                if (respuesta.Fallo == FalloClaude.NoInstalado)
                {
                    // No ha llegado a lanzarse: esta oferta no gasta.
                    enCurso = null;
                    parada = "No se encuentra claude.exe (usa --ruta-claude)." + (resultados.Count == 0 ? " No se ha lanzado nada." : "");
                    errores.WriteLine(parada);
                    codigo = CodigoNoInstalado;
                    break;
                }

                // Sin coste conocido cuenta el presupuesto entero, como ReglasGasto.GastoComputable.
                var coste = respuesta.CosteUsd ?? definicion.PresupuestoUsd;
                gastado += coste;
                enCursoContada = true;
                // La cortada con Ctrl+C no puntúa (no ha llegado a responder): solo cuenta su gasto. Si el Ctrl+C llega cuando
                // ya había respondido, cuenta entera y se para antes de la siguiente.
                if (respuesta.Fallo == FalloClaude.Cancelado) corte.ThrowIfCancellationRequested();
                enCurso = null;
                var (encaje, pega) = Leer(respuesta.SalidaEstructurada);
                resultados.Add(new ResultadoOferta(caso.Id, caso.Encaje, encaje, coste, pega, respuesta.Fallo?.ToString()));
                consola.WriteLine($"{caso.Id}: esperado {caso.Encaje}, obtenido {encaje?.ToString() ?? "sin respuesta"} ({coste:0.00} USD, acumulado {gastado:0.00})");
                Escribir(entrada, resultados, gastado, version, ParadaEnCurso, reloj);
            }
        }
        catch (OperationCanceledException) when (corte.IsCancellationRequested)
        {
            parada = "Cortada a mano (Ctrl+C)." + OfertaSinConstar(enCurso, enCursoContada, definicion.PresupuestoUsd);
            codigo = CodigoCtrlC;
        }
        catch (Exception e)
        {
            errores.WriteLine(e.ToString());
            parada = $"Cortada por un error ({e.Message})." + OfertaSinConstar(enCurso, enCursoContada, definicion.PresupuestoUsd);
            codigo = CodigoError;
        }
        finally
        {
            // Si no se puede escribir el resumen, se dice, pero sin tapar por qué se ha cortado (ni su código).
            try
            {
                consola.WriteLine(Escribir(entrada, resultados, gastado, version, parada, reloj));
            }
            catch (Exception e)
            {
                errores.WriteLine($"No se ha podido escribir el resumen en {entrada.Salida}: {e}");
                if (codigo == CodigoBien) codigo = CodigoError;
            }
        }
        return codigo;
    }

    // La oferta que estaba en curso puede haber gastado sin que conste: se dice en el resumen.
    private static string OfertaSinConstar(string? enCurso, bool contada, decimal presupuesto) =>
        enCurso is null
            ? ""
            : $" La oferta en curso ({enCurso}) no puntúa y su coste real no se conoce: puede haber gastado hasta su presupuesto ({presupuesto:0.00} USD), o algo más, "
                + (contada ? "y en el coste total solo va lo que se ha podido contar de ella (su presupuesto, si no se sabe)." : "sin que conste en el coste total.");

    private static string Escribir(EntradaEvaluacion entrada, List<ResultadoOferta> resultados, decimal gastado, string? version, string? parada, IClock reloj)
    {
        var puntuacion = PuntuacionEncaje.Calcular(resultados.Select(r => new CasoPuntuado(r.Esperado, r.Obtenido)));
        var resumen = Resumen(puntuacion, resultados, entrada.Casos.Count, gastado, entrada.Tope, entrada.HashPrompt, version, parada, reloj.AhoraUtc);
        File.WriteAllText(Path.Combine(entrada.Salida, "resumen.md"), resumen);
        File.WriteAllText(Path.Combine(entrada.Salida, "resultados.json"), JsonSerializer.Serialize(resultados, new JsonSerializerOptions(entrada.Json) { WriteIndented = true }));
        return resumen;
    }

    // El encaje solo vale con el texto exacto de uno de los cuatro niveles; si no, cuenta como sin respuesta.
    private static (Encaje? Encaje, string? Pega) Leer(JsonElement? salida)
    {
        if (salida is not { ValueKind: JsonValueKind.Object } objeto) return (null, null);
        var texto = objeto.TryGetProperty("encaje", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        var encaje = PuntuacionEncaje.Niveles.Select(n => (Encaje?)n).FirstOrDefault(n => n.ToString() == texto);
        var pega = objeto.TryGetProperty("pega", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        return (encaje, pega);
    }

    private static string Resumen(ResultadoPuntuacion p, List<ResultadoOferta> resultados, int total, decimal gastado, decimal tope, string hash,
        string? version, string? parada, DateTime ahoraUtc)
    {
        static string Celda(string? texto) => (texto ?? "").ReplaceLineEndings(" ").Replace("|", "\\|");
        var r = new StringBuilder();
        r.AppendLine("# Evaluación del encaje (datos-ejemplo/encaje contra perfil-ejemplo.md)").AppendLine();
        r.AppendLine($"- Fecha (UTC): {ahoraUtc:yyyy-MM-dd HH:mm}");
        r.AppendLine($"- Hash SHA-256 de la plantilla del prompt: `{hash}`");
        r.AppendLine($"- Claude Code: {version ?? "versión desconocida"}");
        r.AppendLine($"- Evaluadas: {p.Total} de {total}. {parada ?? "Completa."}");
        r.AppendLine($"- Exactos: {p.Exactos}; a un nivel: {p.AUnNivel}; exactos o a un nivel: {p.Exactos + p.AUnNivel}; lejos: {p.Lejos}; sin respuesta: {p.SinRespuesta}");
        r.AppendLine($"- Coste total: {gastado:0.00} USD (tope {tope:0.00})");
        if (ConsolaEvaluacion.AvisoTope(gastado, tope) is { } aviso) r.AppendLine($"- **{aviso}**");
        r.AppendLine();
        r.AppendLine("## Matriz de confusión (filas: esperado; columnas: obtenido)").AppendLine();
        r.AppendLine("| | " + string.Join(" | ", PuntuacionEncaje.Niveles) + " |");
        r.AppendLine("|---|" + string.Concat(PuntuacionEncaje.Niveles.Select(_ => "---|")));
        for (var fila = 0; fila < PuntuacionEncaje.Niveles.Count; fila++)
            r.AppendLine($"| {PuntuacionEncaje.Niveles[fila]} | " + string.Join(" | ", Enumerable.Range(0, PuntuacionEncaje.Niveles.Count).Select(c => p.Matriz[fila, c])) + " |");
        r.AppendLine().AppendLine("## Por oferta").AppendLine();
        r.AppendLine("| Oferta | Esperado | Obtenido | Coste (USD) | Pega |").AppendLine("|---|---|---|---|---|");
        foreach (var o in resultados)
            r.AppendLine($"| {o.Id} | {o.Esperado} | {o.Obtenido?.ToString() ?? $"sin respuesta ({o.Fallo ?? "no se entiende"})"} | {o.CosteUsd:0.00} | {Celda(o.Pega)} |");
        return r.ToString();
    }
}
