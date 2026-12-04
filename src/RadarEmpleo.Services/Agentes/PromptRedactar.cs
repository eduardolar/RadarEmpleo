using System.Text;
using System.Text.RegularExpressions;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Agentes;

/// <summary>Un tramo de texto de un .docx tal como va al prompt de Redactar y de Revisar (<see cref="De"/>).</summary>
/// <param name="Id">El identificador que le da la app (<c>p12.t2</c>): <see cref="PromptRedactar.EsIdTramo"/>.</param>
/// <param name="Texto">Lo que ve y reescribe Claude: el <see cref="Tramo.Nucleo"/>, sin los espacios de los bordes. Con
/// ellos, el prompt lo enseñaría como fijo (no se ve letra a letra).</param>
/// <param name="Fijo">No se puede cambiar (fechas, niveles de idioma, correo, teléfono, direcciones): se enseña marcado.</param>
/// <param name="Antes">Los espacios del principio en el documento (<see cref="Tramo.Antes"/>). No van al prompt: solo
/// sirven para buscar una cita del revisor que cruza dos tramos de un párrafo (<see cref="SalidaRevisar"/>).</param>
/// <param name="Despues">Los del final (<see cref="Tramo.Despues"/>).</param>
public sealed record TramoRedactar(string Id, string Texto, bool Fijo = false, string Antes = "", string Despues = "")
{
    /// <summary>El de un tramo leído del .docx: su núcleo, si es fijo y sus bordes.</summary>
    public static TramoRedactar De(Tramo tramo) => new(tramo.Id, tramo.Nucleo, tramo.Fijo, tramo.Antes, tramo.Despues);
}

/// <summary>Un fallo que hay que corregir: de las reglas de la app o del revisor. También es un dato, no una orden.</summary>
/// <param name="Documento"><see cref="PromptRedactar.DocumentoCv"/> o <see cref="PromptRedactar.DocumentoCarta"/>.</param>
/// <param name="Tramo">El tramo del fallo (<see cref="PromptRedactar.EsIdTramo"/>), o null si es del documento entero.</param>
/// <param name="Cita">El texto exacto del documento, si lo hay.</param>
public sealed record FalloRedactar(string Documento, string? Tramo, string? Cita, string Problema, string? Arreglo);

/// <summary>Lo que va al prompt de Redactar. Todo lo da la app: nada sale del cuerpo de una petición.</summary>
/// <param name="Modalidad">Ya en texto («Híbrido (2 días en Madrid)»).</param>
/// <param name="TextoOferta">El texto descargado por la app (o el pegado en la ficha), o null si no se ha podido leer.</param>
/// <param name="Encaje">El del análisis de encaje, ya en texto («Medio»).</param>
/// <param name="Cv">Los tramos del CV de partida, en el orden del documento. Siempre el de partida, también en una corrección:
/// es, con el perfil, lo único que prueba lo que la persona tiene.</param>
/// <param name="Carta">Los de la carta de partida, o null si no se pide carta.</param>
/// <param name="CvAnterior">En una corrección, los tramos del CV tal como los dejó la vuelta anterior (los mismos
/// identificadores y en el mismo orden que <paramref name="Cv"/>); null en la primera redacción.</param>
/// <param name="CartaAnterior">Lo mismo para la carta.</param>
/// <param name="Fallos">Lo que hay que corregir; null o vacía en la primera redacción.</param>
/// <param name="OfertaRecortada">La descarga solo trajo el principio de la página.</param>
/// <param name="ConCorreo">Se pide también el correo de envío (F8b).</param>
/// <param name="OfertaPegada">El texto de la oferta lo ha pegado la persona en la ficha.</param>
public sealed record DatosRedactar(
    string Empresa,
    string Puesto,
    string? Enlace,
    string? Ubicacion,
    string? Modalidad,
    string? TextoOferta,
    string? Encaje,
    string? Pega,
    string? Analisis,
    string Perfil,
    IReadOnlyList<TramoRedactar> Cv,
    IReadOnlyList<TramoRedactar>? Carta = null,
    IReadOnlyList<TramoRedactar>? CvAnterior = null,
    IReadOnlyList<TramoRedactar>? CartaAnterior = null,
    IReadOnlyList<FalloRedactar>? Fallos = null,
    bool OfertaRecortada = false,
    bool ConCorreo = false,
    bool OfertaPegada = false);

/// <summary>Los tramos de un documento tal como van al prompt, y cuáles se ofrecen para cambiar.</summary>
/// <param name="Partida">Las líneas del documento de partida.</param>
/// <param name="Anterior">Las de la versión anterior, o null si no la hay.</param>
/// <param name="Ofrecidos">Los identificadores que Claude puede cambiar: los que ha visto en todas las versiones y sin
/// <see cref="PromptRedactar.MarcaFijo"/>. Un cambio a cualquier otro tramo se rechaza.</param>
public sealed record TramosPrompt(string Partida, string LecturaPartida, string? Anterior, string? LecturaAnterior, IReadOnlySet<string> Ofrecidos);

/// <summary>
/// Monta el prompt de Redactar con su plantilla embebida y <see cref="PlantillaPrompt.RellenarPorSecciones"/>: la ficha, la
/// oferta, el análisis de encaje, el perfil, los tramos del CV y de la carta de partida, los de la versión anterior y los
/// fallos van cada uno en su bloque, con una clave distinta por bloque y por redacción. Salvo por esas claves, es pura.
/// </summary>
public static partial class PromptRedactar
{
    /// <summary>Largo máximo del texto de la oferta y del perfil en el prompt, los mismos que en AnalizarEncaje.</summary>
    public const int LargoOferta = PromptAnalizarEncaje.LargoOferta;
    public const int LargoPerfil = PromptAnalizarEncaje.LargoPerfil;

    /// <summary>Largo máximo de la pega y del análisis de encaje: los de su esquema.</summary>
    public const int LargoPega = 2000;
    public const int LargoAnalisis = 8000;

    /// <summary>
    /// Largo máximo del texto de un tramo (uno más largo se enseña recortado y con <see cref="MarcaFijo"/>) y de todos los
    /// tramos de un documento, con sus saltos de línea.
    /// </summary>
    public const int LargoTramo = 2000;
    public const int LargoDocumento = 20_000;

    /// <summary>Largo máximo del identificador de un tramo, el mismo que en el esquema.</summary>
    public const int LargoIdTramo = 40;

    /// <summary>Largo máximo de la lista de fallos y de cada uno de sus campos (los del esquema de Revisar).</summary>
    public const int LargoFallos = 15_000;
    public const int LargoCampoFallo = 300;

    /// <summary>Cómo es el identificador de un tramo («p12.t2»); es también el patrón del esquema (<c>prompts/redactar.schema.json</c>).</summary>
    public const string PatronIdTramo = @"^p[0-9]+\.t[0-9]+$";

    /// <summary>Los dos valores de <see cref="FalloRedactar.Documento"/>.</summary>
    public const string DocumentoCv = "CV";
    public const string DocumentoCarta = "Carta";

    public const string MarcaFijo = "FIJO";
    public const string OfertaSinLeer = "no se ha podido leer: trabaja con la ficha y el análisis y dilo en las dudas";
    public const string SinAnalisis = "(sin análisis)";
    public const string SinCarta = "(sin carta)";
    public const string LecturaSinCarta = "no se pide carta: `carta` es null";
    public const string SinAnterior = "(no hay)";
    public const string LecturaSinAnterior = "no hay: es la primera redacción";
    public const string SinFallos = "(ninguno)";
    public const string LecturaSinFallos = "ninguno";

    /// <param name="nuevaClave">De dónde salen las claves de los bloques; por defecto, al azar (los tests ponen las suyas).</param>
    /// <exception cref="ArgumentException">Los tramos o los fallos no valen (<see cref="Tramos"/>, <see cref="FalloRedactar"/>):
    /// son errores de código, porque los tramos los numera la app y los fallos los limpia quien llama.</exception>
    public static string Montar(DatosRedactar datos, Func<string>? nuevaClave = null)
    {
        var (cv, carta) = TramosDe(datos);
        if (datos.Fallos?.FirstOrDefault(f => f.Documento is not (DocumentoCv or DocumentoCarta) || (f.Tramo is not null && !EsIdTramo(f.Tramo))) is not null)
            throw new ArgumentException("Hay un fallo con un documento que no es CV ni Carta o con un tramo que no vale.", nameof(datos));
        // Los fallos son de una versión anterior: sin ella no hay nada que corregir, y el prompt diría dos cosas a la vez.
        if (datos.Fallos is { Count: > 0 } && datos.CvAnterior is null)
            throw new ArgumentException("Hay fallos sin la versión anterior del CV.", nameof(datos));
        if (datos.Carta is null && datos.Fallos?.FirstOrDefault(f => f.Documento == DocumentoCarta) is not null)
            throw new ArgumentException("Hay un fallo de una carta que no se pide.", nameof(datos));

        var (fallos, cuantosFallos) = Lineas((datos.Fallos ?? []).Select(Fallo), LargoFallos);
        var totalFallos = datos.Fallos?.Count ?? 0;

        var valores = DatosCandidatura(datos.Empresa, datos.Puesto, datos.Enlace, datos.Ubicacion, datos.Modalidad, datos.TextoOferta,
            datos.OfertaRecortada, datos.OfertaPegada, OfertaSinLeer, datos.Encaje, datos.Pega, datos.Analisis, datos.Perfil);
        valores["conCorreo"] = new(datos.ConCorreo ? "sí" : "no", 2);
        valores["lecturaCv"] = new(cv.LecturaPartida, 200);
        valores["cv"] = new(cv.Partida, LargoDocumento, UnaLinea: false);
        valores["lecturaCarta"] = new(carta?.LecturaPartida ?? LecturaSinCarta, 200);
        valores["carta"] = new(carta?.Partida ?? SinCarta, LargoDocumento, UnaLinea: false);
        valores["lecturaCvAnterior"] = new(cv.LecturaAnterior ?? LecturaSinAnterior, 200);
        valores["cvAnterior"] = new(cv.Anterior ?? SinAnterior, LargoDocumento, UnaLinea: false);
        valores["lecturaCartaAnterior"] = new(carta?.LecturaAnterior ?? LecturaSinAnterior, 200);
        valores["cartaAnterior"] = new(carta?.Anterior ?? SinAnterior, LargoDocumento, UnaLinea: false);
        valores["lecturaFallos"] = new(LecturaFallos(cuantosFallos, totalFallos), 200);
        valores["fallos"] = new(cuantosFallos == 0 ? SinFallos : fallos, LargoFallos, UnaLinea: false);
        return PlantillaPrompt.RellenarPorSecciones(Prompts.Plantilla(DefinicionesTareas.Redactar), valores, nuevaClave);
    }

    /// <summary>
    /// Los datos de los bloques FICHA (sin el correo), OFERTA, ANALISIS y PERFIL, los mismos en Redactar y en Revisar.
    /// </summary>
    /// <param name="ofertaSinLeer">Lo que dice el título de la oferta si no se ha podido leer.</param>
    internal static Dictionary<string, DatoPrompt> DatosCandidatura(string empresa, string puesto, string? enlace, string? ubicacion,
        string? modalidad, string? textoOferta, bool ofertaRecortada, bool ofertaPegada, string ofertaSinLeer, string? encaje, string? pega, string? analisisEncaje,
        string perfilBusqueda)
    {
        // Como en AnalizarEncaje: se mide lo que de verdad entraría, para avisar justo cuando la plantilla recorta.
        var oferta = PlantillaPrompt.Normalizar(textoOferta, unaLinea: false, neutralizar: false);
        var perfil = PlantillaPrompt.Normalizar(perfilBusqueda, unaLinea: false, neutralizar: false);
        var analisis = PlantillaPrompt.Normalizar(analisisEncaje, unaLinea: false, neutralizar: false);
        var leida = oferta.Length > 0;
        var lecturaOferta = PromptAnalizarEncaje.Lectura(oferta, ofertaRecortada, ofertaPegada, ofertaSinLeer);
        return new Dictionary<string, DatoPrompt>
        {
            ["empresa"] = new(empresa, 200),
            ["puesto"] = new(puesto, 300),
            ["enlace"] = new(PlantillaPrompt.EnlaceSeguro(enlace), 2000),
            ["ubicacion"] = new(ubicacion, 200),
            ["modalidad"] = new(modalidad, 400),
            ["lecturaOferta"] = new(lecturaOferta, 200),
            ["oferta"] = new(leida ? oferta : "(sin texto)", LargoOferta, UnaLinea: false),
            ["encaje"] = new(encaje, 50),
            ["pega"] = new(pega, LargoPega),
            ["analisis"] = new(analisis.Length > 0 ? analisis : SinAnalisis, LargoAnalisis, UnaLinea: false),
            ["lecturaPerfil"] = new(perfil.Length > LargoPerfil ? PromptAnalizarEncaje.PerfilRecortado : PromptAnalizarEncaje.PerfilEntero, 200),
            ["perfil"] = new(perfil, LargoPerfil, UnaLinea: false)
        };
    }

    /// <summary>
    /// Los tramos que <see cref="Montar"/> ofrece a Claude para cambiar con estos datos, del CV y de la carta (vacío si no
    /// se pide): quien aplica la respuesta rechaza los cambios a cualquier otro.
    /// <para>Un tramo ofrecido se puede dejar vacío, pero no el único con texto de su párrafo ni más de
    /// <see cref="SalidaRedactar.MaximoVaciados"/> por documento (<see cref="SalidaRedactar.Comprobar"/>).</para>
    /// </summary>
    /// <exception cref="ArgumentException">Como en <see cref="Tramos"/>.</exception>
    public static (IReadOnlySet<string> Cv, IReadOnlySet<string> Carta) Ofrecidos(DatosRedactar datos)
    {
        var (cv, carta) = TramosDe(datos);
        return (cv.Ofrecidos, carta?.Ofrecidos ?? new HashSet<string>());
    }

    private static (TramosPrompt Cv, TramosPrompt? Carta) TramosDe(DatosRedactar datos)
    {
        if (datos.Carta is null && datos.CartaAnterior is not null)
            throw new ArgumentException("Hay versión anterior de una carta que no se pide.", nameof(datos));
        if (datos.CvAnterior is null && datos.CartaAnterior is not null)
            throw new ArgumentException("Hay versión anterior de la carta y no del CV.", nameof(datos));
        return (Tramos(datos.Cv, datos.CvAnterior), datos.Carta is null ? null : Tramos(datos.Carta, datos.CartaAnterior));
    }

    /// <summary>¿Vale como identificador de un tramo? «p12.t2», hasta <see cref="LargoIdTramo"/>.</summary>
    public static bool EsIdTramo(string? id) =>
        // En .NET «$» también vale antes de un salto de línea final: la coincidencia tiene que ser el texto entero.
        id is { Length: > 0 and <= LargoIdTramo } && IdTramo().Match(id).Length == id.Length;

    /// <summary>
    /// Los tramos de un documento, uno por línea y en su orden: «[p12.t2] texto» los que se ofrecen para cambiar y
    /// «[p3.t1 FIJO] texto» los fijos. El texto va en una línea y limpio, así que un tramo no puede fingir que es dos ni
    /// cerrar el bloque, y la marca de fijo va dentro de los corchetes del principio, que solo escribe la app.
    /// <para>Además de los que la app da por fijos, se enseñan con <see cref="MarcaFijo"/> todos los que el prompt no
    /// enseña letra a letra: los que cambian al limpiarlos (saltos de línea, espacios al principio o al final, caracteres
    /// invisibles, formas que NFKC convierte), los que llevan tabuladores y los de más de <see cref="LargoTramo"/> (que van
    /// recortados). Así, lo que Claude ve de un tramo ofrecido es exactamente lo que sustituye. Un tramo vacío en el
    /// documento de partida también es fijo: no es un hueco donde escribir. En la versión anterior, en cambio, un tramo
    /// vacío es uno que Claude vació: se enseña sin texto («[p2.t1]») y se sigue ofreciendo, para poder devolverlo. Con
    /// versión anterior, un tramo es fijo si lo es en cualquiera de las dos.</para>
    /// <para>Hasta <see cref="LargoDocumento"/>: el primero que no cabe entero y los que van detrás se quedan fuera, el
    /// título lo dice y no se ofrecen. También la usa el prompt de Revisar (<see cref="PromptRevisar"/>).</para>
    /// </summary>
    /// <exception cref="ArgumentException">No hay tramos, hay un identificador que no vale o repetido, o la versión
    /// anterior no trae los mismos identificadores en el mismo orden.</exception>
    public static TramosPrompt Tramos(IReadOnlyList<TramoRedactar> partida, IReadOnlyList<TramoRedactar>? anterior = null)
    {
        if (partida.Count == 0) throw new ArgumentException("El documento no trae tramos.", nameof(partida));
        if (partida.FirstOrDefault(t => !EsIdTramo(t.Id)) is not null)
            throw new ArgumentException("Hay un tramo con un identificador que no vale.", nameof(partida));
        if (partida.Select(t => t.Id).Distinct(StringComparer.Ordinal).Count() != partida.Count)
            throw new ArgumentException("Hay tramos con el identificador repetido.", nameof(partida));
        if (anterior is not null && !anterior.Select(t => t.Id).SequenceEqual(partida.Select(t => t.Id), StringComparer.Ordinal))
            throw new ArgumentException("La versión anterior no trae los mismos tramos que el documento de partida.", nameof(anterior));

        var fijos = partida.Where(t => EsFijo(t, dePartida: true)).Concat((anterior ?? []).Where(t => EsFijo(t, dePartida: false)))
            .Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var (textoPartida, lecturaPartida, vistos) = Documento(partida, fijos);
        var ofrecidos = vistos.Where(id => !fijos.Contains(id)).ToHashSet(StringComparer.Ordinal);
        if (anterior is null) return new TramosPrompt(textoPartida, lecturaPartida, null, null, ofrecidos);

        var (textoAnterior, lecturaAnterior, vistosAntes) = Documento(anterior, fijos);
        ofrecidos.IntersectWith(vistosAntes);
        return new TramosPrompt(textoPartida, lecturaPartida, textoAnterior, lecturaAnterior, ofrecidos);
    }

    /// <summary>Lo que dice el título de un bloque de tramos: cuántos van, cuántos son fijos y, si no caben todos, de cuántos.</summary>
    public static string LecturaTramos(int cuantos, int total, int fijos) =>
        (cuantos == total
            ? $"los {total}, en el orden del documento"
            : $"solo los {cuantos} primeros de {total}: no caben todos y los que no ves no se pueden cambiar")
        + $"; {fijos} con {MarcaFijo}, que no se pueden cambiar";

    /// <summary>Lo que dice el título del bloque de fallos.</summary>
    public static string LecturaFallos(int cuantos, int total) =>
        total == 0 ? LecturaSinFallos
        : cuantos == total ? $"los {total}: es una corrección"
        : $"solo los {cuantos} primeros de {total}: es una corrección";

    // La app lo da por fijo, o el prompt no lo enseña letra a letra (al limpiarlo cambia, lleva tabuladores o no cabe), o
    // está vacío en el documento de partida.
    private static bool EsFijo(TramoRedactar tramo, bool dePartida) =>
        tramo.Fijo || !SeVeTalCual(tramo.Texto) || (dePartida && tramo.Texto.Length == 0);

    /// <summary>
    /// ¿El prompt enseña este texto letra a letra? No, si lleva tabuladores, si al limpiarlo cambia (saltos de línea,
    /// espacios en los bordes, invisibles, formas que NFKC convierte) o si pasa de <see cref="LargoTramo"/>: un tramo así
    /// se enseña con <see cref="MarcaFijo"/> y ya no se ofrece.
    /// </summary>
    public static bool SeVeTalCual(string texto) =>
        !texto.Contains('\t') && texto.Length <= LargoTramo && string.Equals(Mostrado(texto), texto, StringComparison.Ordinal);

    /// <summary>El texto de un tramo tal como entra en el prompt (sin recortar): en una línea, sin invisibles y con NFKC.</summary>
    internal static string Mostrado(string texto) => PlantillaPrompt.Normalizar(texto, unaLinea: true, neutralizar: false);

    private static (string Texto, string Lectura, IReadOnlyList<string> Vistos) Documento(IReadOnlyList<TramoRedactar> tramos, HashSet<string> fijos)
    {
        var (texto, cuantos) = Lineas(
            // Un tramo vacío va sin nada detrás de los corchetes: nunca «(sin dato)», que Claude podría copiar como texto.
            tramos.Select(t => $"[{t.Id}{(fijos.Contains(t.Id) ? " " + MarcaFijo : "")}] {Textos.Recortar(Mostrado(t.Texto), LargoTramo)}".TrimEnd()),
            LargoDocumento);
        var vistos = tramos.Take(cuantos).Select(t => t.Id).ToList();
        return (texto, LecturaTramos(cuantos, tramos.Count, vistos.Count(fijos.Contains)), vistos);
    }

    private static string Fallo(FalloRedactar fallo) =>
        $"- Documento: {fallo.Documento} | Tramo: {fallo.Tramo ?? "(sin dato)"}"
        + $" | Cita: {PromptRastreo.Campo(fallo.Cita, LargoCampoFallo)} | Problema: {PromptRastreo.Campo(fallo.Problema, LargoCampoFallo)}"
        + $" | Arreglo: {PromptRastreo.Campo(fallo.Arreglo, LargoCampoFallo)}";

    /// <summary>Las líneas que caben enteras en <paramref name="largo"/>, con sus saltos: nunca media línea.</summary>
    internal static (string Texto, int Cuantas) Lineas(IEnumerable<string> lineas, int largo)
    {
        var texto = new StringBuilder();
        var cuantas = 0;
        foreach (var linea in lineas)
        {
            var conSalto = cuantas == 0 ? linea.Length : linea.Length + 1;
            if (texto.Length + conSalto > largo) break;
            if (cuantas > 0) texto.Append('\n');
            texto.Append(linea);
            cuantas++;
        }
        return (texto.ToString(), cuantas);
    }

    [GeneratedRegex(PatronIdTramo, RegexOptions.CultureInvariant)]
    private static partial Regex IdTramo();
}
