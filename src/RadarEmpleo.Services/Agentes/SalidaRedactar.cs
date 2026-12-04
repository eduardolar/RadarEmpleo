using System.Globalization;
using System.Text;
using System.Text.Json;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Agentes;

/// <summary>Lo que propone el redactor, ya comprobado contra su esquema (<c>prompts/redactar.schema.json</c>).</summary>
/// <param name="Cv">Los textos nuevos de los tramos del CV, tal como llegan (los comprueba <see cref="SalidaRedactar.Comprobar"/>).</param>
/// <param name="Carta">Los de la carta; vacía si no los trae.</param>
/// <param name="Cambios">Lo que ha cambiado, limpio para enseñarlo (como los textos de <see cref="SalidaRevisar"/>).</param>
public sealed record PropuestaRedactar(IReadOnlyList<CambioTramo> Cv, IReadOnlyList<CambioTramo> Carta, IReadOnlyList<string> Cambios,
    IReadOnlyList<string> Puentes, IReadOnlyList<string> Dudas);

/// <summary>Un documento de partida tal como se ofreció a Claude.</summary>
/// <param name="Partida">Todos sus tramos, también los fijos.</param>
/// <param name="Ofrecidos">Los que Claude puede cambiar (<see cref="PromptRedactar.Ofrecidos"/>): cambiar cualquier otro es un fallo.</param>
/// <param name="Anteriores">Lo que ya escribió la vuelta anterior (en una corrección); los cambios nuevos van encima.</param>
public sealed record DocumentoRedactar(IReadOnlyList<Tramo> Partida, IReadOnlySet<string> Ofrecidos, IReadOnlyList<CambioTramo> Anteriores);

/// <summary>Lo que queda de una propuesta: lo que hay que escribir en cada documento y lo que falla.</summary>
/// <param name="Cv">Los textos de los tramos ofrecidos del CV como quedan (los de la vuelta anterior con los nuevos encima).
/// Es la versión anterior de la siguiente corrección, también si hay fallos.</param>
/// <param name="Fallos">Los de las reglas de la app (<see cref="ReglasCandidatura"/>) y los de los textos que no se
/// pueden enseñar tal cual en la siguiente vuelta. Si hay alguno, no se escribe nada.</param>
public sealed record RedaccionComprobada(IReadOnlyList<CambioTramo> Cv, IReadOnlyList<CambioTramo> Carta, IReadOnlyList<FalloCandidatura> Fallos);

/// <summary>
/// Comprueba la salida de Redactar, sin BD ni reloj. <see cref="Leer"/> la mira contra su esquema (si no cumple,
/// <see cref="ReglaNegocioException"/> con <see cref="MensajesEjecucion.SalidaNoValida"/>); <see cref="Comprobar"/>, contra
/// los documentos de partida y las reglas de la app: lo que falla vuelve a Claude en la corrección.
/// </summary>
public static class SalidaRedactar
{
    /// <summary>Los topes del esquema.</summary>
    public const int MaximoCambiosCv = 25, MaximoTramosCarta = 10, MaximoCambios = 10, MaximoPuentes = 6, MaximoDudas = 6;
    public const int LargoAsunto = 150, LargoCuerpo = 1500;

    /// <summary>Tramos que se pueden vaciar en un documento, como mucho.</summary>
    public const int MaximoVaciados = 3;

    public const string ProblemaFijo =
        "El texto lleva saltos de línea, tabuladores o caracteres que no se ven, y así no se puede volver a corregir.";
    public const string ArregloFijo = "Escríbelo en una sola línea, solo con letras, cifras, espacios y signos de puntuación corrientes.";
    public const string ProblemaLineaVacia = "Vacías lo único que tiene texto en su línea: quedaría una línea (o una viñeta) en blanco.";
    public const string ArregloLineaVacia = "Acorta ese texto en vez de vaciarlo, o déjalo como estaba.";
    public const string ArregloVaciados = "Acorta los demás en vez de vaciarlos.";

    /// <summary>El problema cuando se vacían demasiados tramos de un documento.</summary>
    public static string ProblemaVaciados(int cuantos) =>
        $"Vacías {cuantos} tramos y en un documento se pueden vaciar {MaximoVaciados} como mucho.";

    private static readonly string[] CamposSalida = ["cv", "carta", "correo", "cambios", "puentes", "dudas"];
    private static readonly string[] CamposCv = ["cambios"];
    private static readonly string[] CamposCarta = ["tramos"];
    private static readonly string[] CamposCambio = ["tramo", "texto"];
    private static readonly string[] CamposCorreo = ["asunto", "cuerpo"];

    /// <summary>
    /// Las propiedades exactas del esquema (ni otras, ni repetidas, ni con otras mayúsculas), con sus tipos y largos en
    /// caracteres Unicode. El correo (F8b) se comprueba pero no se usa. Una carta que no se ha pedido no se escribe: quien
    /// aplica la propuesta solo mira la carta si la pidió.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No cumple el esquema.</exception>
    public static PropuestaRedactar Leer(JsonElement? salida)
    {
        try
        {
            if (Interpretar(salida) is { } propuesta) return propuesta;
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            // Un sustituto suelto en un texto: el lector de JSON no lo admite.
        }
        throw new ReglaNegocioException(MensajesEjecucion.SalidaNoValida);
    }

    /// <summary>
    /// Lo que va a quedar escrito en cada documento y lo que falla. Los textos nuevos pasan a NFC (una tilde escrita aparte se
    /// une a su letra), todos los espacios (duros, finos…) pasan a espacio normal y se quitan los de los bordes (los pone el
    /// documento: <see cref="ReglasTramo.ConBordes"/>).
    /// Lo que NFKC cambiaría (ancho completo, «½», «™», superíndices…; salvo <see cref="PlantillaPrompt.Conservados"/>) no se
    /// convierte en silencio: es un fallo que nombra el carácter (<see cref="ProblemaCaracteres"/>). Si el prompt de la
    /// siguiente vuelta no lo enseñaría tal cual (<see cref="PromptRedactar.SeVeTalCual"/>:
    /// tabuladores, saltos de línea, invisibles, demasiado largo), dejaría el tramo como FIJO y ya no se podría corregir: es
    /// un fallo (<see cref="ProblemaFijo"/>) y no se aplica. También fallan, en el documento como va a quedar, vaciar lo
    /// único con texto de un párrafo (<see cref="ProblemaLineaVacia"/>) y vaciar más de <see cref="MaximoVaciados"/>
    /// tramos (<see cref="ProblemaVaciados"/>); un tramo con letras o cifras que se queda sin ellas («.», «-») cuenta como
    /// vaciado. Lo demás pasa por
    /// <see cref="ReglasCandidatura"/>, con los tramos no ofrecidos como fijos y con lo de la vuelta anterior incluido
    /// (se comprueba el documento como va a quedar).
    /// </summary>
    /// <param name="carta">Null si no se pide carta.</param>
    /// <param name="textoCvBase">Lo que dice de verdad la experiencia de la persona (el PERFIL): el nombre de la empresa del
    /// CV de partida que aparezca ahí no es un resto (<see cref="DatosReglasCandidatura.TextoCvBase"/>).</param>
    /// <param name="otrasEmpresas">Las demás empresas de la app (<see cref="DatosReglasCandidatura.OtrasEmpresas"/>).</param>
    /// <param name="textoOferta">El puesto y el texto de la oferta (<see cref="DatosReglasCandidatura.TextoOferta"/>).</param>
    public static RedaccionComprobada Comprobar(DocumentoRedactar cv, DocumentoRedactar? carta, PropuestaRedactar propuesta,
        string? empresaDestino, string? empresaCvPartida, string? textoCvBase = null, IReadOnlyList<string>? otrasEmpresas = null,
        string? textoOferta = null)
    {
        var fallos = new List<FalloCandidatura>();
        var (paraReglasCv, cvQueda) = Documento(TipoDocumento.CV, cv, propuesta.Cv, fallos);
        var (paraReglasCarta, cartaQueda) = carta is null ? (new List<CambioTramo>(), new List<CambioTramo>()) : Documento(TipoDocumento.Carta, carta, propuesta.Carta, fallos);
        fallos.AddRange(ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = ComoFijos(cv),
            CambiosCv = paraReglasCv,
            Carta = carta is null ? [] : ComoFijos(carta),
            CambiosCarta = paraReglasCarta,
            EmpresaDestino = empresaDestino,
            EmpresaCvPartida = empresaCvPartida,
            TextoCvBase = textoCvBase,
            OtrasEmpresas = otrasEmpresas ?? [],
            TextoOferta = textoOferta
        }));
        return new RedaccionComprobada(cvQueda, cartaQueda, fallos);
    }

    private static (List<CambioTramo> ParaReglas, List<CambioTramo> Queda) Documento(TipoDocumento tipo, DocumentoRedactar documento,
        IReadOnlyList<CambioTramo> nuevos, List<FalloCandidatura> fallos)
    {
        var aplicables = new List<CambioTramo>();
        foreach (var nuevo in nuevos)
        {
            var texto = Normalizado(nuevo.Texto);
            var cita = Textos.Recortar(SalidaRevisar.Comparable(texto), ReglasCandidatura.LargoMaximoCampo).Trim();
            if (ProblemaCaracteres(texto) is { } problema) fallos.Add(new FalloCandidatura(tipo, nuevo.Tramo, cita, problema, ArregloFijo));
            else if (PromptRedactar.SeVeTalCual(texto)) aplicables.Add(nuevo with { Texto = texto });
            else fallos.Add(new FalloCandidatura(tipo, nuevo.Tramo, cita, ProblemaFijo, ArregloFijo));
        }
        var tocados = aplicables.Select(c => c.Tramo).ToHashSet(StringComparer.Ordinal);
        var paraReglas = documento.Anteriores.Where(a => !tocados.Contains(a.Tramo)).Concat(aplicables).ToList();
        // Lo que queda solo lleva tramos ofrecidos, uno por tramo (el último): lo demás ya es un fallo de las reglas.
        var queda = paraReglas.Where(c => documento.Ofrecidos.Contains(c.Tramo))
            .GroupBy(c => c.Tramo, StringComparer.Ordinal).Select(g => g.Last()).ToList();
        Vaciados(tipo, documento.Partida, queda, fallos);
        return (paraReglas, queda);
    }

    /// <summary>Los fallos de los tramos vaciados, mirando el documento como va a quedar.</summary>
    private static void Vaciados(TipoDocumento tipo, IReadOnlyList<Tramo> partida, List<CambioTramo> queda, List<FalloCandidatura> fallos)
    {
        var finales = queda.ToDictionary(c => c.Tramo, c => c.Texto, StringComparer.Ordinal);
        var dePartida = partida.ToDictionary(t => t.Id, t => t.Nucleo, StringComparer.Ordinal);
        // Vaciado: tenía letras o cifras y se queda sin ninguna (también «.» o «-» en vez de un texto).
        var vaciados = queda.Where(c => !TieneTexto(c.Texto) && dePartida.TryGetValue(c.Tramo, out var antes) && TieneTexto(antes))
            .Select(c => c.Tramo).ToList();
        foreach (var vaciado in vaciados)
        {
            var parrafo = Parrafo(vaciado);
            var conTexto = partida.Any(t => t.Id != vaciado && Parrafo(t.Id) == parrafo
                && TieneTexto(finales.TryGetValue(t.Id, out var final) ? final : t.Nucleo));
            if (!conTexto) fallos.Add(new FalloCandidatura(tipo, vaciado, "", ProblemaLineaVacia, ArregloLineaVacia));
        }
        if (vaciados.Count > MaximoVaciados) fallos.Add(new FalloCandidatura(tipo, null, "", ProblemaVaciados(vaciados.Count), ArregloVaciados));
    }

    /// <summary>«p12» de «p12.t2».</summary>
    private static string Parrafo(string id) => id[..Math.Max(0, id.IndexOf('.', StringComparison.Ordinal))];

    /// <summary>Tiene alguna letra o cifra que se vea: un guion, una viñeta suelta o un invisible no cuentan como texto.</summary>
    private static bool TieneTexto(string texto) => Textos.QuitarInvisibles(texto).Any(char.IsLetterOrDigit);

    /// <summary>
    /// En NFC (si se puede: con un sustituto suelto se queda como está y ya falla luego), con todos los espacios
    /// (<see cref="UnicodeCategory.SpaceSeparator"/>: duros, finos, de ancho fijo…) como espacios normales y sin los de los bordes.
    /// </summary>
    private static string Normalizado(string texto)
    {
        try
        {
            texto = texto.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            // Un sustituto suelto: no se puede normalizar.
        }
        return string.Create(texto.Length, texto, (destino, origen) =>
        {
            for (var i = 0; i < origen.Length; i++)
                destino[i] = char.GetUnicodeCategory(origen[i]) == UnicodeCategory.SpaceSeparator ? ' ' : origen[i];
        }).Trim();
    }

    /// <summary>
    /// «Lleva "½", que no se escribe tal cual: usa "1/2".», con los caracteres que <see cref="PlantillaPrompt.Nfkc"/>
    /// cambiaría (tres como mucho), o null si no hay ninguno. Los que no se ven van por su código («U+2009»). Una marca que
    /// se combina con un carácter conservado («º» con una tilde encima) también es rara: <see cref="PlantillaPrompt.Nfkc"/>
    /// no la toca, pero no es la tipografía corriente que se conserva.
    /// </summary>
    public static string? ProblemaCaracteres(string texto)
    {
        var raros = new List<(string Original, string Corriente)>();
        Rune? anterior = null;
        foreach (var runa in texto.EnumerateRunes())
        {
            var original = runa.ToString();
            var raro = anterior is { } a && EsMarca(runa) && a.IsBmp && PlantillaPrompt.Conservados.Contains((char)a.Value)
                ? (Nombre(original) + $" detrás de \"{a}\"", $"\"{a}\"")
                : Corriente(original) is var corriente && corriente != original ? (Nombre(original), Nombre(corriente)) : default;
            anterior = runa;
            if (raro.Item1 is null || raros.Contains(raro)) continue;
            raros.Add(raro);
            if (raros.Count == 3) break;
        }
        if (raros.Count == 0) return null;
        return $"Lleva {string.Join(" y ", raros.Select(r => r.Original))}, que no se {(raros.Count == 1 ? "escribe" : "escriben")} "
            + $"tal cual: usa {string.Join(" y ", raros.Select(r => r.Corriente))}.";
    }

    // Entre comillas, o por su código si es un carácter que no se ve («U+2009»); un espacio normal es «un espacio».
    private static string Nombre(string texto) =>
        texto == " " ? "un espacio"
        : texto.EnumerateRunes().All(SeVe) ? $"\"{texto}\""
        : string.Join(" ", texto.EnumerateRunes().Select(r => $"U+{r.Value:X4}"));

    private static bool SeVe(Rune runa) => !Rune.IsWhiteSpace(runa) && !EsMarca(runa) && Rune.GetUnicodeCategory(runa) is not
        (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
        or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned);

    private static bool EsMarca(Rune runa) => Rune.GetUnicodeCategory(runa) is
        UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    // Lo que pondría NFKC, con la barra de fracción («1⁄2») como barra normal; un sustituto suelto se queda como está.
    private static string Corriente(string caracter)
    {
        try
        {
            return PlantillaPrompt.Nfkc(caracter).Replace((char)0x2044, '/');
        }
        catch (ArgumentException)
        {
            return caracter;
        }
    }

    private static List<Tramo> ComoFijos(DocumentoRedactar documento) =>
        [.. documento.Partida.Select(t => t.Fijo || documento.Ofrecidos.Contains(t.Id) ? t : t with { Fijo = true })];

    private static PropuestaRedactar? Interpretar(JsonElement? salida)
    {
        if (salida is not { ValueKind: JsonValueKind.Object } objeto || SalidaRevisar.Campos(objeto, CamposSalida) is not { } campos) return null;
        if (campos["cv"] is not { ValueKind: JsonValueKind.Object } cv || SalidaRevisar.Campos(cv, CamposCv) is not { } camposCv
            || Cambios(camposCv["cambios"], MaximoCambiosCv, ReglasCandidatura.LargoMaximoCv) is not { } cambiosCv)
            return null;

        IReadOnlyList<CambioTramo> cambiosCarta = [];
        if (campos["carta"].ValueKind != JsonValueKind.Null)
        {
            if (campos["carta"].ValueKind != JsonValueKind.Object || SalidaRevisar.Campos(campos["carta"], CamposCarta) is not { } camposCarta
                || Cambios(camposCarta["tramos"], MaximoTramosCarta, ReglasCandidatura.LargoMaximoCarta) is not { } tramos)
                return null;
            cambiosCarta = tramos;
        }

        if (campos["correo"].ValueKind != JsonValueKind.Null
            && (campos["correo"].ValueKind != JsonValueKind.Object || SalidaRevisar.Campos(campos["correo"], CamposCorreo) is not { } correo
                || !EsTexto(correo["asunto"], 1, LargoAsunto) || !EsTexto(correo["cuerpo"], 1, LargoCuerpo)))
            return null;

        if (Frases(campos["cambios"], MaximoCambios) is not { } cambios || Frases(campos["puentes"], MaximoPuentes) is not { } puentes
            || Frases(campos["dudas"], MaximoDudas) is not { } dudas)
            return null;
        return new PropuestaRedactar(cambiosCv, cambiosCarta, cambios, puentes, dudas);
    }

    private static List<CambioTramo>? Cambios(JsonElement lista, int maximo, int largo)
    {
        if (lista.ValueKind != JsonValueKind.Array || lista.GetArrayLength() > maximo) return null;
        var cambios = new List<CambioTramo>();
        foreach (var elemento in lista.EnumerateArray())
        {
            if (elemento.ValueKind != JsonValueKind.Object || SalidaRevisar.Campos(elemento, CamposCambio) is not { } campos
                || campos["tramo"].ValueKind != JsonValueKind.String || !PromptRedactar.EsIdTramo(campos["tramo"].GetString())
                || !EsTexto(campos["texto"], 0, largo))
                return null;
            cambios.Add(new CambioTramo(campos["tramo"].GetString()!, campos["texto"].GetString()!));
        }
        return cambios;
    }

    private static List<string>? Frases(JsonElement lista, int maximo)
    {
        if (lista.ValueKind != JsonValueKind.Array || lista.GetArrayLength() > maximo) return null;
        var frases = new List<string>();
        foreach (var elemento in lista.EnumerateArray())
        {
            if (SalidaRevisar.Texto(elemento) is not { } frase) return null;
            frases.Add(frase);
        }
        return frases;
    }

    private static bool EsTexto(JsonElement elemento, int minimo, int maximo) =>
        elemento.ValueKind == JsonValueKind.String && elemento.GetString()!.EnumerateRunes().Count() is var largo
        && largo >= minimo && largo <= maximo;
}
