using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Los fallos y sugerencias de la última revisión, como se guardan en <see cref="Preparacion.InformeRevisorJson"/>: de las
/// reglas de la app (Redactar, D2) o del revisor (Revisar, D3). Los fallos van a Claude en la corrección.
/// </summary>
public sealed record InformePreparacion(IReadOnlyList<FalloCandidatura> Fallos, IReadOnlyList<string> Sugerencias)
{
    /// <summary>
    /// Lo que el revisor ve mal en un tramo fijo (<see cref="RevisionValidada.RevisarAMano"/>): una preparación Lista con
    /// algo aquí es «Lista, con avisos», y la persona lo arregla a mano antes de enviar. Vacía en los informes de antes.
    /// </summary>
    public IReadOnlyList<AvisoAMano> RevisarAMano { get; init; } = [];

    /// <summary>
    /// Los documentos que la persona ya ha dado por corregidos a mano («Ya lo he corregido», <see cref="DocumentoCorregidoService"/>):
    /// con todos, se quitan también los avisos que no dicen de qué documento son. null (y no se escribe) hasta el primero.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TipoDocumento>? Corregidos { get; init; }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public string Serializar() => JsonSerializer.Serialize(this, Json);

    /// <summary>El informe guardado, o null si no hay o no se entiende.</summary>
    public static InformePreparacion? Leer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<InformePreparacion>(json, Json) is { Fallos: not null, Sugerencias: not null } informe
                ? informe with { RevisarAMano = informe.RevisarAMano ?? [] } : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Los fallos como los lleva el prompt de Redactar; los de la carta, solo si se pide.</summary>
    public IReadOnlyList<FalloRedactar> ParaRedactar(bool conCarta) =>
    [
        .. Fallos.Where(f => f.Documento == TipoDocumento.CV || (conCarta && f.Documento == TipoDocumento.Carta))
            .Select(f => new FalloRedactar(f.Documento == TipoDocumento.CV ? PromptRedactar.DocumentoCv : PromptRedactar.DocumentoCarta,
                f.Tramo, f.Cita.Length > 0 ? f.Cita : null, f.Problema, f.Arreglo))
    ];
}

/// <summary>Lo que dejó escrito una vuelta (<c>vuelta-n\propuesta.json</c>): la versión anterior de la siguiente corrección.</summary>
/// <param name="Cv">Los cambios de Claude en el CV.</param>
/// <param name="Carta">Los cambios de Claude en la carta.</param>
/// <param name="FechaCarta">La fecha que puso la app en la carta (<see cref="RadarEmpleo.Domain.FechaCarta"/>), aparte: no es
/// un cambio de Claude. Las vueltas siguientes y el revisor usan esta, no la de su día. Null si la carta no tiene fecha.</param>
public sealed record PropuestaGuardada(IReadOnlyList<CambioTramo> Cv, IReadOnlyList<CambioTramo> Carta, CambioTramo? FechaCarta = null);

/// <summary>
/// De qué preparación es la copia de partida (<c>partida.json</c>): con una BD nueva, los ids se repiten y la carpeta de
/// otra preparación no vale.
/// </summary>
/// <param name="Carta">La ruta de la carta de partida, o null si no se pidió.</param>
public sealed record OrigenPartida(string Cv, string? Carta, DateTime FechaAlta);

/// <summary>
/// La carpeta de trabajo de una preparación, dentro de la de datos de la app (nunca en Curriculum):
/// <c>preparaciones\&lt;id&gt;\</c> con la copia de los documentos de partida (<c>partida-cv.docx</c>,
/// <c>partida-carta.docx</c>: se leen una vez y valen para todas las vueltas), de dónde salieron (<c>partida.json</c>) y una <c>vuelta-n\</c> por vuelta, con
/// <c>propuesta.json</c>, <c>cv.docx</c>, <c>cv.pdf</c>, <c>carta.docx</c> y <c>carta.pdf</c>. Revisar (D3) lee de aquí.
/// </summary>
public sealed class CarpetaPreparacion(string carpetaPreparaciones, int preparacionId)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Cuando ya no está la carpeta de una preparación que ya había escrito documentos: se borra al arrancar cuando lleva
    /// mucho tiempo en reposo, y con ella todas sus vueltas.
    /// </summary>
    public const string MensajeBorrada =
        "Los documentos de esta preparación ya no están: se borran cuando lleva mucho tiempo terminada. Hay que empezar otra preparación.";

    public string Raiz { get; } = Path.Combine(carpetaPreparaciones, preparacionId.ToString(CultureInfo.InvariantCulture));

    /// <summary>Si la carpeta sigue en el disco.</summary>
    public bool Existe => Directory.Exists(Raiz);

    public string Partida(TipoDocumento tipo) => Path.Combine(Raiz, $"partida-{Nombre(tipo)}.docx");

    public string Vuelta(int vuelta) => Path.Combine(Raiz, $"vuelta-{vuelta.ToString(CultureInfo.InvariantCulture)}");

    public string Docx(int vuelta, TipoDocumento tipo) => Path.Combine(Vuelta(vuelta), $"{Nombre(tipo)}.docx");

    public string Pdf(int vuelta, TipoDocumento tipo) => Path.Combine(Vuelta(vuelta), $"{Nombre(tipo)}.pdf");

    public string Propuesta(int vuelta) => Path.Combine(Vuelta(vuelta), "propuesta.json");

    public string Origen => Path.Combine(Raiz, "partida.json");

    /// <summary>
    /// Borra la carpeta si no es de esta preparación: su <c>partida.json</c> falta (se quedó a medias), no se entiende o
    /// dice otro CV de partida u otra fecha de alta (la de otra preparación con el mismo id, de una BD anterior).
    /// </summary>
    public void DescartarSiNoEsDe(string cvPartida, DateTime fechaAlta)
    {
        if (!Directory.Exists(Raiz)) return;
        OrigenPartida? origen;
        try
        {
            origen = JsonSerializer.Deserialize<OrigenPartida>(File.ReadAllText(Origen), Json);
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            origen = null;
        }
        if (origen?.Cv != cvPartida || origen.FechaAlta != fechaAlta) Directory.Delete(Raiz, recursive: true);
    }

    /// <summary>Apunta de dónde sale la copia de partida, si todavía no está apuntado.</summary>
    public void GuardarOrigen(OrigenPartida origen)
    {
        if (!File.Exists(Origen)) File.WriteAllText(Origen, JsonSerializer.Serialize(origen, Json));
    }

    /// <summary>Lo que dejó escrito esa vuelta, o null si no está o no se entiende.</summary>
    public PropuestaGuardada? LeerPropuesta(int vuelta)
    {
        try
        {
            return JsonSerializer.Deserialize<PropuestaGuardada>(File.ReadAllText(Propuesta(vuelta)), Json) is { Cv: not null, Carta: not null } p
                ? p : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Vacía la carpeta de esa vuelta (la de un intento anterior del mismo paso) y guarda la propuesta.</summary>
    public void EmpezarVuelta(int vuelta, PropuestaGuardada propuesta)
    {
        var carpeta = Vuelta(vuelta);
        if (Directory.Exists(carpeta)) Directory.Delete(carpeta, recursive: true);
        Directory.CreateDirectory(carpeta);
        File.WriteAllText(Propuesta(vuelta), JsonSerializer.Serialize(propuesta, Json));
    }

    /// <summary>Guarda la copia del documento de partida si todavía no está (nunca la cambia: es la de toda la preparación).</summary>
    public void GuardarPartida(TipoDocumento tipo, byte[] contenido)
    {
        Directory.CreateDirectory(Raiz);
        var destino = Partida(tipo);
        var temporal = destino + ".tmp";
        File.WriteAllBytes(temporal, contenido);
        try
        {
            File.Move(temporal, destino, overwrite: false);
        }
        catch (IOException) when (File.Exists(destino))
        {
            File.Delete(temporal);
        }
    }

    private static string Nombre(TipoDocumento tipo) => tipo == TipoDocumento.CV ? "cv" : "carta";
}
