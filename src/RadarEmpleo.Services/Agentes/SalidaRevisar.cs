using System.Text.Json;
using System.Text.RegularExpressions;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// La revisión ya comprobada. Los fallos son <see cref="FalloCandidatura"/>, como los de las reglas de la app, porque los
/// dos van al redactor en la corrección; uno en un tramo que el redactor no puede cambiar va con <c>Corregible = false</c>.
/// </summary>
/// <param name="Avisos">Uno por fallo descartado porque su cita no está en el documento, para el log de la ejecución. No
/// llevan la cita ni nada del CV: solo el documento y el tramo.</param>
public sealed record RevisionValidada(VeredictoRevision Veredicto, IReadOnlyList<FalloCandidatura> Fallos, IReadOnlyList<string> Sugerencias,
    IReadOnlyList<string> Avisos);

/// <summary>
/// Comprueba la salida de Revisar contra su esquema (<c>prompts/revisar.schema.json</c>) y contra los documentos revisados,
/// sin BD ni reloj. Si no cumple, <see cref="ReglaNegocioException"/> con <see cref="MensajesEjecucion.SalidaNoValida"/>:
/// <list type="bullet">
/// <item>Las propiedades exactas del esquema (ni otras, ni repetidas, ni con otras mayúsculas), con sus tipos y largos.</item>
/// <item>Con <c>Lista</c> no puede haber fallos; con <c>Corregir</c>, al menos uno.</item>
/// <item>Un fallo de la carta solo si hay carta, y su <c>tramo</c>, si viene, tiene que existir en ese documento.</item>
/// </list>
/// Un fallo cuya <c>cita</c> no está en el documento (en su tramo, si lo da) se descarta con un aviso, sin tumbar la salida;
/// pero si con <c>Corregir</c> se descartan todos, la salida no vale. La cita se busca letra a letra tras dejar el texto
/// como se enseña en el prompt (en una línea, sin invisibles, NFKC) y con los espacios seguidos como uno solo.
/// </summary>
public static partial class SalidaRevisar
{
    /// <summary>Los topes del esquema.</summary>
    public const int MaximoFallos = 15, MaximoSugerencias = 8, LargoCampo = PromptRedactar.LargoCampoFallo;

    public const string Lista = "Lista", Corregir = "Corregir";

    private static readonly string[] CamposSalida = ["veredicto", "fallos", "sugerencias"];
    private static readonly string[] CamposFallo = ["documento", "tramo", "cita", "problema", "arreglo"];

    /// <exception cref="ReglaNegocioException">La salida no vale (véase la clase).</exception>
    /// <exception cref="ArgumentException">Los tramos de <paramref name="datos"/> no valen (<see cref="PromptRevisar.Tramos"/>).</exception>
    public static RevisionValidada Validar(JsonElement? salida, DatosRevisar datos)
    {
        var (tramosCv, tramosCarta) = PromptRevisar.Tramos(datos);
        var crudo = Leer(salida) ?? throw NoValida();
        var (veredicto, fallos, sugerencias) = crudo;
        if (veredicto == VeredictoRevision.Lista ? fallos.Count > 0 : fallos.Count == 0) throw NoValida();

        var validos = new List<FalloCandidatura>();
        var avisos = new List<string>();
        foreach (var fallo in fallos)
        {
            var (documento, ofrecidos) = fallo.Documento == TipoDocumento.CV
                ? (datos.Cv, tramosCv.Ofrecidos)
                : (datos.Carta ?? throw NoValida(), tramosCarta!.Ofrecidos);
            var enDocumento = fallo.Tramo is null
                ? documento
                : documento.Where(t => t.Id == fallo.Tramo).ToList() is { Count: 1 } uno ? uno : throw NoValida();
            if (!Contiene(enDocumento, fallo.Cita))
            {
                avisos.Add($"Se descarta un fallo del revisor: su cita no está en {(fallo.Documento == TipoDocumento.CV ? "el CV" : "la carta")}"
                    + (fallo.Tramo is null ? "." : $" (tramo {fallo.Tramo})."));
                continue;
            }
            validos.Add(fallo with { Corregible = fallo.Tramo is null || ofrecidos.Contains(fallo.Tramo) });
        }
        if (veredicto == VeredictoRevision.Corregir && validos.Count == 0) throw NoValida();
        return new RevisionValidada(veredicto, validos, sugerencias, avisos);
    }

    /// <summary>
    /// El texto como se compara una cita: como se enseña en el prompt (en una línea, sin invisibles, NFKC) y con cada tramo
    /// de espacios como uno solo.
    /// </summary>
    public static string Comparable(string texto) =>
        Espacios().Replace(PromptRedactar.Mostrado(texto), " ").Trim();

    // La cita está en un tramo, o en el documento entero con los tramos seguidos (con espacio entre ellos o sin él: los de
    // un mismo párrafo van pegados en el .docx y el prompt los enseña uno por línea).
    private static bool Contiene(IReadOnlyList<TramoRedactar> tramos, string cita)
    {
        var buscada = Comparable(cita);
        if (buscada.Length == 0) return false;
        return Comparable(string.Join(' ', tramos.Select(t => t.Texto))).Contains(buscada, StringComparison.Ordinal)
            || Comparable(string.Concat(tramos.Select(t => t.Texto))).Contains(buscada, StringComparison.Ordinal);
    }

    private static (VeredictoRevision Veredicto, List<FalloCandidatura> Fallos, List<string> Sugerencias)? Leer(JsonElement? salida)
    {
        if (salida is not { ValueKind: JsonValueKind.Object } objeto || Campos(objeto, CamposSalida) is not { } campos) return null;
        if (campos["veredicto"] is not { ValueKind: JsonValueKind.String } textoVeredicto) return null;
        VeredictoRevision veredicto;
        switch (textoVeredicto.GetString())
        {
            case Lista: veredicto = VeredictoRevision.Lista; break;
            case Corregir: veredicto = VeredictoRevision.Corregir; break;
            default: return null;
        }

        if (campos["fallos"] is not { ValueKind: JsonValueKind.Array } listaFallos || listaFallos.GetArrayLength() > MaximoFallos) return null;
        var fallos = new List<FalloCandidatura>();
        foreach (var elemento in listaFallos.EnumerateArray())
        {
            if (Fallo(elemento) is not { } fallo) return null;
            fallos.Add(fallo);
        }

        if (campos["sugerencias"] is not { ValueKind: JsonValueKind.Array } listaSugerencias
            || listaSugerencias.GetArrayLength() > MaximoSugerencias) return null;
        var sugerencias = new List<string>();
        foreach (var elemento in listaSugerencias.EnumerateArray())
        {
            if (Texto(elemento) is not { } sugerencia) return null;
            sugerencias.Add(sugerencia);
        }
        return (veredicto, fallos, sugerencias);
    }

    private static FalloCandidatura? Fallo(JsonElement elemento)
    {
        if (elemento.ValueKind != JsonValueKind.Object || Campos(elemento, CamposFallo) is not { } campos) return null;
        TipoDocumento documento;
        switch (campos["documento"] is { ValueKind: JsonValueKind.String } d ? d.GetString() : null)
        {
            case PromptRedactar.DocumentoCv: documento = TipoDocumento.CV; break;
            case PromptRedactar.DocumentoCarta: documento = TipoDocumento.Carta; break;
            default: return null;
        }
        string? tramo = null;
        if (campos["tramo"].ValueKind != JsonValueKind.Null)
        {
            if (campos["tramo"].ValueKind != JsonValueKind.String || !PromptRedactar.EsIdTramo(campos["tramo"].GetString())) return null;
            tramo = campos["tramo"].GetString();
        }
        if (Texto(campos["cita"]) is not { } cita || Texto(campos["problema"]) is not { } problema || Texto(campos["arreglo"]) is not { } arreglo)
            return null;
        return new FalloCandidatura(documento, tramo, cita, problema, arreglo);
    }

    /// <summary>
    /// Un texto del esquema (de 1 a <see cref="LargoCampo"/> caracteres) ya limpio para guardarlo y enseñarlo: en una línea,
    /// sin invisibles, NFKC y con los espacios seguidos como uno solo; null si no es un texto, se pasa de largo o se queda vacío.
    /// </summary>
    private static string? Texto(JsonElement elemento)
    {
        if (elemento.ValueKind != JsonValueKind.String || elemento.GetString() is not { Length: > 0 and <= LargoCampo } texto) return null;
        var limpio = Comparable(texto);
        return limpio.Length > 0 ? limpio : null;
    }

    /// <summary>Las propiedades del objeto si son justo esas, cada una una vez y con esas mayúsculas; si no, null.</summary>
    private static Dictionary<string, JsonElement>? Campos(JsonElement objeto, string[] nombres)
    {
        var campos = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var propiedad in objeto.EnumerateObject())
            if (!nombres.Contains(propiedad.Name, StringComparer.Ordinal) || !campos.TryAdd(propiedad.Name, propiedad.Value)) return null;
        return campos.Count == nombres.Length ? campos : null;
    }

    private static ReglaNegocioException NoValida() => new(MensajesEjecucion.SalidaNoValida);

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Espacios();
}
