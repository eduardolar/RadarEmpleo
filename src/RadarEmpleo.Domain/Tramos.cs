using System.Text.RegularExpressions;

namespace RadarEmpleo.Domain;

/// <summary>
/// Un trozo de texto de un .docx con un mismo formato: runs seguidos de un párrafo. Es la unidad que Claude puede
/// reescribir al preparar una candidatura (F8): propone un texto nuevo por <see cref="Id"/> y la app lo escribe.
/// </summary>
/// <remarks>
/// Los espacios de los bordes (los que separan el tramo de los de al lado: «Desarrollador » antes de «Java» en
/// negrita) no se mandan a Claude ni se reescriben: van aparte en <see cref="Antes"/> y <see cref="Despues"/>, y al
/// escribir el texto nuevo se vuelven a poner (<see cref="ReglasTramo.ConBordes"/>). A Claude solo le llega el
/// <see cref="Nucleo"/>.
/// </remarks>
/// <param name="Id">Identificador estable dentro del documento: «p12.t2» es el segundo tramo del párrafo 12.</param>
/// <param name="Nucleo">Texto visible sin los espacios de los bordes; los saltos de línea dentro del párrafo son «\n» y los tabuladores «\t».</param>
/// <param name="Fijo">No se puede cambiar: lleva un dato que no se inventa (<see cref="ReglasTramo.EsFijo"/>), es un campo de Word o no tiene más que espacios.</param>
/// <param name="Documento">De qué documento es: <see cref="TipoDocumento.CV"/> o <see cref="TipoDocumento.Carta"/>.</param>
/// <param name="Antes">Espacios (también tabuladores y saltos de línea) del principio.</param>
/// <param name="Despues">Espacios del final.</param>
public sealed record Tramo(string Id, string Nucleo, bool Fijo, TipoDocumento Documento = TipoDocumento.CV, string Antes = "", string Despues = "")
{
    /// <summary>El texto entero, tal como está en el documento: <see cref="Antes"/>, <see cref="Nucleo"/> y <see cref="Despues"/>.</summary>
    public string Texto => Antes + Nucleo + Despues;

    /// <summary>Parte <paramref name="texto"/> en bordes y núcleo. Un tramo sin más que espacios es siempre fijo.</summary>
    public static Tramo Partir(string id, string texto, bool fijo)
    {
        var (antes, nucleo, despues) = ReglasTramo.Bordes(texto);
        return new Tramo(id, nucleo, fijo || nucleo.Length == 0, Antes: antes, Despues: despues);
    }
}

/// <summary>
/// Por qué un texto de un .docx no se manda a Claude: casi siempre porque no se ve al abrirlo o al imprimirlo, aunque
/// esté en el archivo. El encabezado y el pie sí se ven, pero tampoco se mandan (<see cref="LecturaDocx.AvisoEncabezadoYPie"/>).
/// </summary>
public enum MotivoOculto
{
    /// <summary>Marcado como oculto en Word (<c>w:vanish</c> o <c>w:specVanish</c>).</summary>
    MarcadoOculto,
    /// <summary>Letra del mismo color que el fondo (blanco sobre blanco, por ejemplo).</summary>
    ColorDelFondo,
    /// <summary>Letra de menos de 4 puntos.</summary>
    LetraDiminuta,
    CuadroTexto,
    Comentario,
    NotaAlPie,
    NotaAlFinal,
    Encabezado,
    PiePagina,
    /// <summary>Texto borrado o movido con el control de cambios y sin aceptar: sigue en el archivo.</summary>
    Borrado,
    /// <summary>Letras estrechadas o montadas unas sobre otras hasta no leerse (<c>w:w</c>, <c>w:fitText</c>, <c>w:spacing</c>).</summary>
    LetraComprimida,
    /// <summary>
    /// Un formato que la app no sabe interpretar (un efecto de texto, un color del tema que no existe, un estilo de
    /// tabla que cambia colores según la fila…): ante la duda, no se manda.
    /// </summary>
    FormatoDudoso,
    /// <summary>La instrucción de un campo de Word: lo que hay entre llaves al pulsar Alt+F9.</summary>
    InstruccionCampo,
    /// <summary>El resultado que un campo tiene guardado y que Word sustituye al abrir o al imprimir.</summary>
    ResultadoCampo,
    /// <summary>En una fila de tabla o un renglón de menos de 4 puntos de alto.</summary>
    SinAltura
}

/// <summary>Texto de un .docx que no va en el cuerpo visible. Nunca se manda a Claude; se enseña a Eduardo.</summary>
/// <param name="Motivo">Por qué no se manda.</param>
/// <param name="Texto">El texto, tal cual está en el archivo.</param>
/// <param name="Id">Id del tramo si está en el cuerpo; null si viene de otra parte (comentarios, encabezados…).</param>
public sealed record TramoOculto(MotivoOculto Motivo, string Texto, string? Id);

/// <summary>
/// Lo que se saca de un .docx: lo que se puede mandar a Claude y lo que no. <b>Antes de mandar nada hay que mirar
/// <see cref="Apto"/>:</b> si el documento no es apto, sus tramos no son de fiar.
/// </summary>
/// <param name="Tramos">Tramos visibles del cuerpo, en orden.</param>
/// <param name="TramosOcultos">Texto que no se ve o que está fuera del cuerpo (también el encabezado y el pie). No se manda a Claude.</param>
/// <param name="MotivoNoApto">Si no es null, el documento no sirve como CV de partida, y dice por qué.</param>
public sealed record LecturaDocx(
    IReadOnlyList<Tramo> Tramos,
    IReadOnlyList<TramoOculto> TramosOcultos,
    string? MotivoNoApto)
{
    /// <summary>Largo máximo de cada texto oculto dentro del aviso.</summary>
    public const int LargoCitaAviso = 80;

    /// <summary>Textos ocultos que caben en el aviso; del resto solo se dice cuántos son.</summary>
    public const int CitasAviso = 3;

    public bool Apto => MotivoNoApto is null;

    /// <summary>
    /// El texto visible sin formato (para copiar la carta en un formulario): los tramos de cada párrafo pegados con sus
    /// bordes y los párrafos con texto separados por una línea en blanco. Lo oculto no sale.
    /// </summary>
    public string TextoPlano() =>
        string.Join("\n\n", Tramos.GroupBy(t => t.Id.IndexOf('.') is > 0 and var punto ? t.Id[..punto] : t.Id)
            .Select(p => string.Concat(p.Select(t => t.Texto)).Trim())
            .Where(p => p.Length > 0));

    /// <summary>
    /// Aviso para enseñar a Eduardo si el documento lleva texto que no se ve («Tu CV tiene texto oculto: …»), o null.
    /// Cita los primeros textos, recortados y en una línea. El encabezado y el pie no cuentan: sí se ven.
    /// </summary>
    public string? AvisoTextoOculto =>
        Aviso(TramosOcultos.Where(o => !EsEncabezadoOPie(o)).ToList(), "Tu CV tiene texto oculto",
            "No se manda a Claude; revísalo en Word.");

    /// <summary>
    /// Aviso si el documento tiene encabezado o pie con texto, o null. Se ven al abrirlo, pero la app no los manda a
    /// Claude ni los adapta: salen en la candidatura tal como están.
    /// </summary>
    public string? AvisoEncabezadoYPie =>
        Aviso(TramosOcultos.Where(EsEncabezadoOPie).ToList(), "Tu CV tiene encabezado o pie de página",
            "No se manda a Claude ni se adapta: sale en la candidatura tal como está.");

    private static bool EsEncabezadoOPie(TramoOculto oculto) => oculto.Motivo is MotivoOculto.Encabezado or MotivoOculto.PiePagina;

    private static string? Aviso(List<TramoOculto> ocultos, string principio, string final)
    {
        if (ocultos.Count == 0) return null;
        var citas = ocultos.Take(CitasAviso).Select(o => $"«{Recortar(o.Texto)}» ({Nombre(o.Motivo)})");
        var resto = ocultos.Count - CitasAviso;
        var cola = resto > 0 ? $" y {resto} más" : "";
        return $"{principio}: {string.Join("; ", citas)}{cola}. {final}";
    }

    private static string Recortar(string texto)
    {
        var linea = string.Join(' ', texto.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return linea.Length <= LargoCitaAviso ? linea : linea[..LargoCitaAviso] + "…";
    }

    private static string Nombre(MotivoOculto motivo) => motivo switch
    {
        MotivoOculto.MarcadoOculto => "marcado como oculto",
        MotivoOculto.ColorDelFondo => "del color del fondo",
        MotivoOculto.LetraDiminuta => "letra de menos de 4 puntos",
        MotivoOculto.CuadroTexto => "en un cuadro de texto",
        MotivoOculto.Comentario => "en un comentario",
        MotivoOculto.NotaAlPie => "en una nota al pie",
        MotivoOculto.NotaAlFinal => "en una nota al final",
        MotivoOculto.Encabezado => "en el encabezado",
        MotivoOculto.PiePagina => "en el pie de página",
        MotivoOculto.Borrado => "borrado con el control de cambios",
        MotivoOculto.LetraComprimida => "letra comprimida hasta no leerse",
        MotivoOculto.FormatoDudoso => "con un formato que la app no sabe interpretar",
        MotivoOculto.InstruccionCampo => "en la instrucción de un campo",
        MotivoOculto.ResultadoCampo => "guardado en un campo que Word recalcula",
        MotivoOculto.SinAltura => "en una fila o un renglón sin altura",
        _ => "oculto"
    };
}

/// <summary>Un texto nuevo para un tramo (<see cref="Tramo.Id"/>).</summary>
public sealed record CambioTramo(string Tramo, string Texto);

/// <summary>Reglas puras sobre los tramos de un documento.</summary>
public static partial class ReglasTramo
{
    /// <summary>Por encima de este largo un tramo es fijo sin mirarlo: ningún texto de un CV es tan largo.</summary>
    public const int LargoMaximo = 5000;

    /// <summary>Tiempo máximo de cada expresión regular. Con el tope de largo sobra; si se agota, el tramo es fijo.</summary>
    private const int TiempoMaximoMs = 1000;

    /// <summary>
    /// Los espacios del principio, el texto de en medio y los espacios del final (<see cref="char.IsWhiteSpace(char)"/>:
    /// también tabuladores, saltos de línea y el espacio de no separación). Si solo hay espacios, van todos delante.
    /// </summary>
    public static (string Antes, string Nucleo, string Despues) Bordes(string texto)
    {
        ArgumentNullException.ThrowIfNull(texto);
        var inicio = 0;
        while (inicio < texto.Length && char.IsWhiteSpace(texto[inicio])) inicio++;
        var fin = texto.Length;
        while (fin > inicio && char.IsWhiteSpace(texto[fin - 1])) fin--;
        return (texto[..inicio], texto[inicio..fin], texto[fin..]);
    }

    /// <summary>
    /// El texto que hay que escribir en un tramo: sus bordes alrededor del texto nuevo. Si el texto nuevo está vacío,
    /// el tramo desaparece con sus bordes, salvo que deje pegadas dos palabras: si lo de antes no acaba en espacio y
    /// lo de después no empieza por uno, queda un borde (el de delante, si lo hay) para separarlas.
    /// </summary>
    /// <param name="tramo">El tramo tal como está.</param>
    /// <param name="nuevo">El texto nuevo del núcleo, que es lo que Claude reescribe. Sus espacios de los bordes no cuentan.</param>
    /// <param name="izquierda">Lo que queda justo antes en el párrafo, o vacío si el tramo lo empieza.</param>
    /// <param name="derecha">Lo que queda justo después, o vacío si el tramo lo acaba.</param>
    public static string ConBordes(Tramo tramo, string nuevo, string izquierda, string derecha)
    {
        ArgumentNullException.ThrowIfNull(tramo);
        ArgumentNullException.ThrowIfNull(nuevo);
        // Los bordes ya los pone el tramo: los del texto nuevo se sumarían a ellos.
        nuevo = Bordes(nuevo).Nucleo;
        if (nuevo.Length > 0) return tramo.Antes + nuevo + tramo.Despues;
        var pegaria = izquierda.Length > 0 && !char.IsWhiteSpace(izquierda[^1]) && derecha.Length > 0 && !char.IsWhiteSpace(derecha[0]);
        return !pegaria ? "" : tramo.Antes.Length > 0 ? tramo.Antes : tramo.Despues;
    }

    /// <summary>
    /// Desde estas palabras, un tramo es texto corrido (el resumen de perfil, un párrafo de la carta): un año o un nivel de
    /// idioma no lo hacen fijo (<see cref="EsFijo"/>). Una línea de datos («Grado en Ingeniería Informática, Universidad
    /// de Ejemplo, 2014 – 2018», «Inglés C1») no llega.
    /// </summary>
    public const int PalabrasTextoCorrido = 20;

    /// <summary>
    /// ¿Lleva el texto un dato que no se puede inventar ni retocar? Un correo, un teléfono o una dirección web, siempre; un
    /// año (1900–2099) o un nivel de idioma (A1–C2, «bilingüe», «fluido», <see cref="LlevaAnioONivel"/>), salvo en un texto
    /// corrido (desde <see cref="PalabrasTextoCorrido"/> palabras), que es justo lo que hay que adaptar a cada oferta: ahí
    /// las reglas de la candidatura no dejan cambiar esos datos (<c>ReglasCandidatura</c>). Aunque sea largo, sigue fijo si
    /// lleva un rango de fechas («2019 – 2022», «2019 - actualidad»), un mes con su año («enero de 2019») o empieza por una
    /// titulación («Grado en…»): es una línea de experiencia o de formación. Un tramo fijo se manda a Claude para que lo
    /// lea, pero no lo puede cambiar. Ante la duda (un texto larguísimo, o uno que agota el tiempo), es fijo.
    /// </summary>
    public static bool EsFijo(string? texto)
    {
        if (string.IsNullOrEmpty(texto)) return false;
        if (texto.Length > LargoMaximo) return true;
        try
        {
            if (Correo().IsMatch(texto) || Telefono().IsMatch(texto) || Url().IsMatch(texto)) return true;
            return LlevaAnioONivel(texto)
                && (Palabra().Count(texto) < PalabrasTextoCorrido || RangoFechas().IsMatch(texto) || MesConAnio().IsMatch(texto)
                    || Titulacion().IsMatch(texto));
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    /// <summary>
    /// ¿Lleva un año (1900–2099) o un nivel de idioma (A1–C2, «bilingüe», «fluido»)? Es lo que hacía fijo cualquier tramo
    /// antes de <see cref="PalabrasTextoCorrido"/>: en uno así que se reescribe, esos datos no pueden cambiar.
    /// </summary>
    /// <exception cref="RegexMatchTimeoutException">El texto agota el tiempo de las expresiones.</exception>
    public static bool LlevaAnioONivel(string texto) =>
        Anio().IsMatch(texto) || NivelIdioma().IsMatch(texto) || PalabraNivel().IsMatch(texto);

    /// <summary>Los años (1900–2099) que lleva el texto, sin repetir.</summary>
    public static IReadOnlySet<string> Anios(string texto) =>
        Anio().Matches(texto).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);

    private static readonly string[] Meses =
        ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    /// <summary>Los meses con su año («Enero de 2019», «ene. 2019»), sin repetir y escritos igual: «enero de 2019».</summary>
    public static IReadOnlySet<string> MesesConAnio(string texto)
    {
        var meses = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in MesConAnio().Matches(texto))
        {
            var inicio = m.Groups["mes"].Value.ToLowerInvariant()[..3];
            if (inicio == "set") inicio = "sep";
            meses.Add($"{Meses.First(n => n.StartsWith(inicio, StringComparison.Ordinal))} de {m.Groups["anio"].Value}");
        }
        return meses;
    }

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(19|20)\d{2}\s*[–—-]\s*((19|20)\d{2}|actualidad|presente|hoy)(?![\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TiempoMaximoMs)]
    private static partial Regex RangoFechas();

    [GeneratedRegex(@"(?<!\p{L})(?<mes>enero|febrero|marzo|abril|mayo|junio|julio|agosto|septiembre|setiembre|octubre|noviembre|diciembre|ene|feb|mar|abr|may|jun|jul|ago|sep|sept|oct|nov|dic)\.?\s+(?:del?\s+)?(?<anio>(19|20)\d{2})(?![\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TiempoMaximoMs)]
    private static partial Regex MesConAnio();

    [GeneratedRegex(@"^(Grado|Máster|Master|Licenciatura|Diplomatura|Doctorado|Ciclo|CFGS|CFGM|FP|Técnico Superior)(?!\p{L})",
        RegexOptions.CultureInvariant, TiempoMaximoMs)]
    private static partial Regex Titulacion();

    // Una palabra: letras seguidas («S.L.» son dos; «2019» ninguna).
    [GeneratedRegex(@"\p{L}+", RegexOptions.CultureInvariant, TiempoMaximoMs)]
    private static partial Regex Palabra();

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(19|20)\d{2}(?![\p{L}\p{N}])", RegexOptions.CultureInvariant, TiempoMaximoMs)]
    private static partial Regex Anio();

    // En mayúsculas, como se escriben: «a2» o «c1» dentro de una palabra no son un nivel.
    [GeneratedRegex(@"(?<![\p{L}\p{N}])[ABC][12](?![\p{L}\p{N}])", RegexOptions.CultureInvariant, TiempoMaximoMs)]
    private static partial Regex NivelIdioma();

    [GeneratedRegex(@"(?<!\p{L})(biling[uü]es?|fluid[oa]s?)(?!\p{L})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TiempoMaximoMs)]
    private static partial Regex PalabraNivel();

    // Solo se prueba desde el principio de cada palabra: así un texto largo sin arrobas se recorre una vez.
    [GeneratedRegex(@"(?<![^\s@])[^\s@]+@[^\s@]+\.[^\s@]+", RegexOptions.CultureInvariant, TiempoMaximoMs)]
    private static partial Regex Correo();

    // Nueve cifras o más, juntas o separadas por espacios, puntos, guiones o paréntesis, con o sin «+34». También la usa
    // ReglasHechos.Nuevos.
    [GeneratedRegex(@"(?<![\p{L}\p{N}])\+?\d(?:[ .\-()]{0,2}\d){8,}(?!\p{L})", RegexOptions.CultureInvariant, TiempoMaximoMs)]
    internal static partial Regex Telefono();

    // Con «http», con «www.» o un dominio suelto («linkedin.com/in/…», «midominio.es»). «.net» y «.io» solo cuentan con
    // una ruta detrás, y «ASP.NET» nunca: son nombres de tecnologías que un CV repite mucho. El dominio se lee de una
    // vez y sin vuelta atrás (grupos atómicos, y solo desde el principio de una palabra), y después se mira en qué acaba,
    // con el país detrás si lo lleva («ejemplo.com.ar», «ejemplo.org.uk»).
    [GeneratedRegex(@"https?://|www\.|(?<![\p{L}\p{N}@.\-])(?!asp\.net)(?>[a-z0-9-]+)(?>(?:\.[a-z0-9-]+)+)(?:(?<=\.(?:com|es|org|eu|dev|me|app|cat)(?:\.[a-z]{2})?)(?![\p{L}\p{N}])|(?<=\.(?:net|io)(?:\.[a-z]{2})?)/[\w~])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TiempoMaximoMs)]
    private static partial Regex Url();
}
