using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// La revisión ya comprobada. Los fallos son <see cref="FalloCandidatura"/>, como los de las reglas de la app, porque los
/// dos van al redactor en la corrección; uno que el redactor no puede arreglar (su cita solo está en tramos que no se le
/// ofrecen) va con <c>Corregible = false</c>.
/// </summary>
/// <param name="Avisos">Uno por fallo descartado (de una carta que no se pide, de un tramo que no está en su documento, o con
/// una cita demasiado corta o que no está). <see cref="SalidaRevisar"/> no escribe en ningún sitio: quien la usa (el
/// manejador de Revisar, D3) tiene que escribirlos en el log de la ejecución. No llevan la cita ni nada del CV: solo el
/// documento y el tramo.</param>
/// <param name="RevisarAMano">Lo que el revisor ve mal en un tramo fijo, que el redactor no puede arreglar: no tumba la
/// revisión, pero la persona lo tiene que ver antes de enviar.</param>
public sealed record RevisionValidada(VeredictoRevision Veredicto, IReadOnlyList<FalloCandidatura> Fallos, IReadOnlyList<string> Sugerencias,
    IReadOnlyList<string> Avisos, IReadOnlyList<AvisoAMano> RevisarAMano);

/// <summary>
/// Algo que hay que revisar a mano antes de enviar: lo que el revisor ve mal en un tramo fijo, que ni el redactor ni la
/// app pueden cambiar (<c>revisarAMano</c> en la salida de Revisar).
/// </summary>
/// <param name="Documento">El documento, o null si sale de una sugerencia que habla de un tramo FIJO (el revisor no
/// siempre usa su campo).</param>
/// <param name="Tramo">El tramo, o null si no es de uno concreto o no está en su documento.</param>
/// <param name="Texto">Lo que dice el revisor, limpio como los demás textos (<see cref="SalidaRevisar.Texto"/>).</param>
public sealed record AvisoAMano(TipoDocumento? Documento, string? Tramo, string Texto)
{
    /// <summary>Para leerlo detrás de unos dos puntos: «en el CV, pon…»; sin documento, el texto con la primera letra en minúscula.</summary>
    public string Frase() => Documento switch
    {
        TipoDocumento.CV => $"en el CV, {Minuscula(Texto)}",
        TipoDocumento.Carta => $"en la carta, {Minuscula(Texto)}",
        _ => Minuscula(Texto)
    };

    // Solo si el resto de la primera palabra ya va en minúsculas: «PDF» y «LinkedIn» se quedan como están.
    private static string Minuscula(string texto) =>
        texto.Length == 0 || texto.Skip(1).TakeWhile(char.IsLetter).Any(char.IsUpper) ? texto : char.ToLowerInvariant(texto[0]) + texto[1..];
}

/// <summary>
/// Comprueba la salida de Revisar contra su esquema (<c>prompts/revisar.schema.json</c>) y contra los documentos revisados,
/// sin BD ni reloj. Si no cumple, <see cref="ReglaNegocioException"/> con <see cref="MensajesEjecucion.SalidaNoValida"/>:
/// <list type="bullet">
/// <item>Las propiedades exactas del esquema (ni otras, ni repetidas, ni con otras mayúsculas), con sus tipos y largos
/// (en caracteres Unicode, como el esquema).</item>
/// <item>Con <c>Lista</c> no puede haber fallos; con <c>Corregir</c>, al menos uno que no se descarte.</item>
/// </list>
/// Lo de <c>revisarAMano</c> nunca se pierde: uno de una carta que no se pide se descarta con su aviso, y uno con un tramo
/// que no está en su documento se queda sin tramo. Una sugerencia que habla de un tramo «FIJO» también pasa a
/// <see cref="RevisionValidada.RevisarAMano"/>, por si el revisor no usa su campo.
/// Se descarta con un aviso, sin tumbar la salida, un fallo de una carta que no se pide, de un <c>tramo</c> que no está en
/// su documento, con una <c>cita</c> de menos de <see cref="LargoMinimoCita"/> caracteres o con una cita que no está en el
/// documento (en su tramo, si lo da). La cita se busca letra a letra tras dejar el texto como se enseña en el prompt (en
/// una línea, sin invisibles, NFKC) y con los espacios seguidos como uno solo; sin tramo, en el documento entero, con los
/// tramos de un mismo párrafo pegados con sus bordes (como en el .docx) y los párrafos separados por un espacio. Si así está en un solo
/// tramo, el fallo se queda con ese tramo.
/// </summary>
public static partial class SalidaRevisar
{
    /// <summary>Los topes del esquema.</summary>
    public const int MaximoFallos = 15, MaximoSugerencias = 8, MaximoAMano = 8, LargoCampo = PromptRedactar.LargoCampoFallo;

    /// <summary>Una cita más corta («a», «.») está en cualquier documento: no prueba nada.</summary>
    public const int LargoMinimoCita = 3;

    public const string Lista = "Lista", Corregir = "Corregir";

    private static readonly string[] CamposSalida = ["veredicto", "fallos", "sugerencias", "revisarAMano"];
    private static readonly string[] CamposFallo = ["documento", "tramo", "cita", "problema", "arreglo"];
    private static readonly string[] CamposAMano = ["documento", "tramo", "texto"];

    /// <exception cref="ReglaNegocioException">La salida no vale (véase la clase).</exception>
    /// <exception cref="ArgumentException">Los tramos de <paramref name="datos"/> no valen (<see cref="PromptRevisar.Tramos"/>).</exception>
    public static RevisionValidada Validar(JsonElement? salida, DatosRevisar datos)
    {
        var (tramosCv, tramosCarta) = PromptRevisar.Tramos(datos);
        var (veredicto, fallos, sugerencias, leidosAMano) = Leer(salida) ?? throw NoValida();
        if (veredicto == VeredictoRevision.Lista ? fallos.Count > 0 : fallos.Count == 0) throw NoValida();

        var validos = new List<FalloCandidatura>();
        var avisos = new List<string>();
        foreach (var fallo in fallos)
        {
            const string Descarte = "Se descarta un fallo del revisor: ";
            var nombre = fallo.Documento == TipoDocumento.CV ? "el CV" : "la carta";
            var (documento, ofrecidos) = fallo.Documento == TipoDocumento.CV
                ? (datos.Cv, tramosCv.Ofrecidos)
                : (datos.Carta, tramosCarta?.Ofrecidos);
            if (documento is null || ofrecidos is null)
            {
                avisos.Add(Descarte + "es de la carta y no se pide carta.");
                continue;
            }
            if (fallo.Tramo is not null && !documento.Any(t => t.Id == fallo.Tramo))
            {
                avisos.Add(Descarte + $"el tramo {fallo.Tramo} no está en {nombre}.");
                continue;
            }
            if (fallo.Cita.EnumerateRunes().Count() < LargoMinimoCita)
            {
                avisos.Add(Descarte + $"su cita en {nombre} está vacía o tiene menos de {LargoMinimoCita} caracteres.");
                continue;
            }
            var donde = Localizar(documento, fallo.Tramo, fallo.Cita);
            if (donde.Count == 0)
            {
                avisos.Add(Descarte + $"su cita no está en {nombre}" + (fallo.Tramo is null ? "." : $" (tramo {fallo.Tramo})."));
                continue;
            }
            validos.Add(fallo with
            {
                Tramo = fallo.Tramo ?? (donde.Count == 1 ? donde.Single() : null),
                Corregible = donde.Any(ofrecidos.Contains)
            });
        }
        if (veredicto == VeredictoRevision.Corregir && validos.Count == 0) throw NoValida();

        var aMano = new List<AvisoAMano>();
        foreach (var aviso in leidosAMano)
        {
            var deDocumento = aviso.Documento == TipoDocumento.CV ? "del CV" : "de la carta";
            var (documento, ofrecidos) = aviso.Documento == TipoDocumento.CV ? (datos.Cv, tramosCv.Ofrecidos) : (datos.Carta, tramosCarta?.Ofrecidos);
            if (documento is null || ofrecidos is null)
            {
                avisos.Add("Se descarta un aviso para revisar a mano del revisor: es de la carta y no se pide carta.");
                continue;
            }
            var tramo = documento.Any(t => t.Id == aviso.Tramo) ? aviso.Tramo : null;
            if (tramo is not null && ofrecidos.Contains(tramo))
            {
                // Es de un tramo que el redactor sí puede cambiar: con Lista se saltaría la corrección, así que es un fallo.
                if (veredicto == VeredictoRevision.Lista)
                {
                    validos.Add(new FalloCandidatura(aviso.Documento!.Value, tramo, "", aviso.Texto, ArregloDeUnTramoOfrecido));
                    continue;
                }
                avisos.Add($"El revisor pide revisar a mano el tramo {tramo} {deDocumento}, que el redactor sí puede cambiar.");
            }
            aMano.Add(aviso with { Tramo = tramo });
        }
        if (validos.Count > 0) veredicto = VeredictoRevision.Corregir;

        // Si el revisor deja en las sugerencias algo de un tramo fijo, tampoco se puede quedar en una sugerencia más.
        foreach (var sugerencia in sugerencias.Where(DeUnTramoFijo))
            if (DeSugerencia(sugerencia, datos) is var aviso && (aviso.Tramo is null || !aMano.Any(a => a.Documento == aviso.Documento && a.Tramo == aviso.Tramo)))
                aMano.Add(aviso);
        return new RevisionValidada(veredicto, validos, [.. sugerencias.Where(s => !DeUnTramoFijo(s))], avisos, [.. aMano.Take(MaximoAMano)]);
    }

    /// <summary>El arreglo de lo que el revisor pide revisar a mano en un tramo que el redactor sí puede cambiar.</summary>
    public const string ArregloDeUnTramoOfrecido = "Corrígelo en este tramo, que sí se puede cambiar.";

    /// <summary>¿Habla de un tramo fijo? Lleva «FIJO» en mayúsculas, como lo marca el prompt.</summary>
    private static bool DeUnTramoFijo(string sugerencia) => Fijo().IsMatch(sugerencia);

    /// <summary>
    /// Una sugerencia sobre un tramo fijo, como aviso para revisar a mano: con el documento y el tramo de su principio
    /// («CV p3.t1 (FIJO): …»), si están, y sin las frases que hablan de FIJO («Al ser FIJO, no es corregible…»), que no
    /// le dicen nada a la persona.
    /// </summary>
    private static AvisoAMano DeSugerencia(string sugerencia, DatosRevisar datos)
    {
        TipoDocumento? documento = null;
        string? tramo = null;
        var texto = sugerencia;
        if (PrefijoFijo().Match(sugerencia) is { Success: true } prefijo)
        {
            documento = prefijo.Groups["doc"].Value == PromptRedactar.DocumentoCv ? TipoDocumento.CV : TipoDocumento.Carta;
            var tramos = documento == TipoDocumento.CV ? datos.Cv : datos.Carta;
            if (tramos is null) documento = null;
            else if (tramos.Any(t => t.Id == prefijo.Groups["tramo"].Value)) tramo = prefijo.Groups["tramo"].Value;
            texto = sugerencia[prefijo.Length..];
        }
        var sinFijo = Fijo().Replace(MarcaFijo().Replace(FraseDeFijo().Replace(texto, " "), " "), " ");
        var limpio = EspacioAntesDeSigno().Replace(Espacios().Replace(sinFijo, " "), "$1").Trim();
        if (limpio.Length == 0) limpio = texto.Trim();
        if (limpio.Length == 0) limpio = sugerencia;
        return new AvisoAMano(documento, tramo, char.ToUpperInvariant(limpio[0]) + limpio[1..]);
    }

    /// <summary>
    /// El texto como se compara una cita: como se enseña en el prompt (en una línea, sin invisibles, en NFKC salvo «º», «ª» y
    /// «…», como <see cref="PlantillaPrompt.Nfkc"/>) y con cada tramo de espacios como uno solo.
    /// </summary>
    public static string Comparable(string texto) => SinEspaciosDeMas(texto).Trim();

    // Como Comparable, pero sin quitar los espacios de los lados: hacen falta para pegar los tramos de un párrafo.
    private static string SinEspaciosDeMas(string texto) =>
        Espacios().Replace(PlantillaPrompt.Nfkc(PlantillaPrompt.QuitarInvisibles(PlantillaPrompt.EnUnaLinea(texto))), " ");

    /// <summary>
    /// Los tramos en los que está la cita (ya comparable): con tramo, ese o ninguno; sin tramo, todos los que toca alguna de
    /// sus apariciones en el documento entero.
    /// </summary>
    private static HashSet<string> Localizar(IReadOnlyList<TramoRedactar> tramos, string? tramo, string cita)
    {
        var donde = new HashSet<string>(StringComparer.Ordinal);
        if (tramo is not null)
        {
            if (SinEspaciosDeMas(tramos.Single(t => t.Id == tramo).Texto).Contains(cita, StringComparison.Ordinal)) donde.Add(tramo);
            return donde;
        }

        var texto = new StringBuilder();
        var trozos = new List<(int Inicio, int Fin, string Id)>();
        string? parrafo = null;
        foreach (var t in tramos)
        {
            // Con sus bordes: entre «Desarrollador » y «Java» del mismo párrafo está el espacio que el núcleo no lleva.
            var normal = SinEspaciosDeMas(t.Antes + t.Texto + t.Despues);
            var suyo = t.Id[..t.Id.IndexOf('.', StringComparison.Ordinal)];
            var acabaEnEspacio = texto.Length > 0 && texto[^1] == ' ';
            if (parrafo is not null && suyo != parrafo && !acabaEnEspacio && !normal.StartsWith(' '))
                texto.Append(' ');
            else if (acabaEnEspacio && normal.StartsWith(' '))
                normal = normal[1..];
            trozos.Add((texto.Length, texto.Length + normal.Length, t.Id));
            texto.Append(normal);
            parrafo = suyo;
        }

        var documento = texto.ToString();
        for (var i = documento.IndexOf(cita, StringComparison.Ordinal); i >= 0; i = documento.IndexOf(cita, i + 1, StringComparison.Ordinal))
            foreach (var (inicio, fin, id) in trozos)
                if (inicio < i + cita.Length && fin > i) donde.Add(id);
        return donde;
    }

    private static (VeredictoRevision Veredicto, List<FalloCandidatura> Fallos, List<string> Sugerencias, List<AvisoAMano> AMano)? Leer(JsonElement? salida)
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

        if (campos["revisarAMano"] is not { ValueKind: JsonValueKind.Array } listaAMano || listaAMano.GetArrayLength() > MaximoAMano) return null;
        var aMano = new List<AvisoAMano>();
        foreach (var elemento in listaAMano.EnumerateArray())
        {
            if (AMano(elemento) is not { } aviso) return null;
            aMano.Add(aviso);
        }
        return (veredicto, fallos, sugerencias, aMano);
    }

    private static AvisoAMano? AMano(JsonElement elemento)
    {
        if (elemento.ValueKind != JsonValueKind.Object || Campos(elemento, CamposAMano) is not { } campos
            || Documento(campos["documento"]) is not { } documento || !Tramo(campos["tramo"], out var tramo)
            || Texto(campos["texto"]) is not { } texto)
            return null;
        return new AvisoAMano(documento, tramo, texto);
    }

    /// <summary>«CV» o «Carta»; null si es otra cosa.</summary>
    private static TipoDocumento? Documento(JsonElement elemento) =>
        (elemento.ValueKind == JsonValueKind.String ? elemento.GetString() : null) switch
        {
            PromptRedactar.DocumentoCv => TipoDocumento.CV,
            PromptRedactar.DocumentoCarta => TipoDocumento.Carta,
            _ => null
        };

    /// <summary>Un tramo del esquema: null o un identificador que vale (<see cref="PromptRedactar.EsIdTramo"/>).</summary>
    private static bool Tramo(JsonElement elemento, out string? tramo)
    {
        tramo = elemento.ValueKind == JsonValueKind.String ? elemento.GetString() : null;
        return elemento.ValueKind == JsonValueKind.Null || PromptRedactar.EsIdTramo(tramo);
    }

    private static FalloCandidatura? Fallo(JsonElement elemento)
    {
        if (elemento.ValueKind != JsonValueKind.Object || Campos(elemento, CamposFallo) is not { } campos
            || Documento(campos["documento"]) is not { } documento || !Tramo(campos["tramo"], out var tramo))
            return null;
        // Una cita que se queda vacía al limpiarla no tumba la salida: el fallo se descarta con su aviso.
        if (Texto(campos["cita"], puedeQuedarVacio: true) is not { } cita || Texto(campos["problema"]) is not { } problema
            || Texto(campos["arreglo"]) is not { } arreglo)
            return null;
        return new FalloCandidatura(documento, tramo, cita, problema, arreglo);
    }

    /// <summary>
    /// Un texto del esquema (de 1 a <see cref="LargoCampo"/> caracteres Unicode) ya limpio para guardarlo y enseñarlo: en una
    /// línea, sin invisibles, NFKC, con los espacios seguidos como uno solo y recortado a <see cref="LargoCampo"/> (NFKC puede
    /// alargarlo); null si no es un texto, se pasa de largo, no se puede normalizar o se queda vacío.
    /// </summary>
    /// <param name="puedeQuedarVacio">La cita: vacía o en blanco vale aquí (se descarta luego, con su aviso).</param>
    internal static string? Texto(JsonElement elemento, bool puedeQuedarVacio = false)
    {
        if (elemento.ValueKind != JsonValueKind.String) return null;
        string limpio;
        try
        {
            var texto = elemento.GetString()!;
            var largo = texto.EnumerateRunes().Count();
            if (largo > LargoCampo || (largo == 0 && !puedeQuedarVacio)) return null;
            limpio = RecortarRunas(Comparable(texto), LargoCampo).TrimEnd();
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            // Un sustituto suelto: ni el lector de JSON ni NFKC lo admiten.
            return null;
        }
        return limpio.Length > 0 || puedeQuedarVacio ? limpio : null;
    }

    /// <summary>Los primeros <paramref name="largo"/> caracteres Unicode como mucho, sin partir un emoji ni una letra con sus marcas.</summary>
    private static string RecortarRunas(string texto, int largo)
    {
        var unidades = 0;
        var runas = 0;
        foreach (var runa in texto.EnumerateRunes())
        {
            if (++runas > largo) return Textos.Recortar(texto, unidades);
            unidades += runa.Utf16SequenceLength;
        }
        return texto;
    }

    /// <summary>Las propiedades del objeto si son justo esas, cada una una vez y con esas mayúsculas; si no, null.</summary>
    internal static Dictionary<string, JsonElement>? Campos(JsonElement objeto, string[] nombres)
    {
        var campos = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var propiedad in objeto.EnumerateObject())
            if (!nombres.Contains(propiedad.Name, StringComparer.Ordinal) || !campos.TryAdd(propiedad.Name, propiedad.Value)) return null;
        return campos.Count == nombres.Length ? campos : null;
    }

    private static ReglaNegocioException NoValida() => new(MensajesEjecucion.SalidaNoValida);

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Espacios();

    [GeneratedRegex(@"(?<![\p{L}\p{N}])FIJO(?![\p{L}\p{N}])", RegexOptions.CultureInvariant)]
    private static partial Regex Fijo();

    [GeneratedRegex(@"^(?<doc>CV|Carta)\s+(?<tramo>p\d+\.t\d+)\s*\(FIJO\):\s*", RegexOptions.CultureInvariant)]
    private static partial Regex PrefijoFijo();

    // Una frase entera (hasta su punto) que solo explica que no se puede corregir: «Al ser FIJO, no es corregible en esta
    // revisión.», «No se puede cambiar.». En las demás solo se quita la palabra (MarcaFijo y Fijo).
    [GeneratedRegex(@"[^.!?]*(?:(?<!\p{L})al\s+ser\s+FIJO(?![\p{L}\p{N}])|(?<!\p{L})no\s+es\s+corregible(?!\p{L})|(?<!\p{L})no\s+se\s+puede\s+cambiar(?!\p{L}))[^.!?]*[.!?]?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FraseDeFijo();

    [GeneratedRegex(@"\(\s*FIJO\s*\)", RegexOptions.CultureInvariant)]
    private static partial Regex MarcaFijo();

    // El espacio que queda delante de un signo al quitar «FIJO» («el tramo FIJO, que…»).
    [GeneratedRegex(@"\s+([,.;:])", RegexOptions.CultureInvariant)]
    private static partial Regex EspacioAntesDeSigno();
}
