using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Documentos;

/// <summary>Los runs de un tramo dentro del documento abierto. <see cref="Oculto"/> y <see cref="Fijo"/> como en el dominio.</summary>
internal sealed record GrupoRuns(string Id, IReadOnlyList<Run> Runs, string Texto, MotivoOculto? Oculto, bool Fijo);

/// <summary>
/// Recorre el cuerpo de un .docx y lo parte en tramos. Lo comparten <see cref="LectorDocx"/> y
/// <see cref="EditorDocx"/>, para que los ids que uno enseña sean los que el otro encuentra.
/// <para>
/// Los párrafos se numeran en el orden del documento, también los de las tablas. Dentro de un párrafo, un tramo son
/// los runs seguidos con el mismo formato y el mismo contenedor (un enlace no se mezcla con lo de fuera). El número
/// de un tramo no depende de su texto: editar un tramo, o dejarlo vacío, no mueve los ids de los demás.
/// </para>
/// </summary>
internal sealed class RecorridoDocx
{
    /// <summary>Medios puntos: por debajo de 4 pt la letra no se lee.</summary>
    private const double TamanoMinimo = 8;

    /// <summary>Diferencia por canal por debajo de la cual dos colores se ven iguales.</summary>
    private const int DiferenciaColor = 16;

    private const int MaximoEstilosEncadenados = 20;

    /// <summary>Campos que no cambian lo que dice el documento. Cualquier otro lo deja fuera como CV de partida.</summary>
    private static readonly HashSet<string> CamposConocidos =
        new(StringComparer.OrdinalIgnoreCase) { "HYPERLINK", "PAGE", "NUMPAGES", "SECTIONPAGES" };

    private static readonly Dictionary<string, string> ColoresResaltado = new(StringComparer.OrdinalIgnoreCase)
    {
        ["yellow"] = "FFFF00", ["green"] = "00FF00", ["cyan"] = "00FFFF", ["magenta"] = "FF00FF",
        ["blue"] = "0000FF", ["red"] = "FF0000", ["darkBlue"] = "000080", ["darkCyan"] = "008080",
        ["darkGreen"] = "008000", ["darkMagenta"] = "800080", ["darkRed"] = "800000", ["darkYellow"] = "808000",
        ["darkGray"] = "808080", ["lightGray"] = "C0C0C0", ["black"] = "000000", ["white"] = "FFFFFF"
    };

    private readonly Dictionary<string, Style> _estilos = new(StringComparer.Ordinal);
    private readonly string? _estiloParrafoPorDefecto;
    private readonly OpenXmlElement? _formatoPorDefecto;
    private readonly List<string> _motivosNoApto = [];

    // Campos complejos abiertos (pueden seguir en otro párrafo): la instrucción de cada uno, o null si ya se revisó.
    private readonly Stack<StringBuilder?> _campos = new();
    private int _camposSimples;

    // Tramo que se está formando.
    private Paragraph _parrafo = null!;
    private int _numeroParrafo;
    private int _numeroTramo;
    private List<Run>? _runs;
    private OpenXmlElement? _contenedor;
    private string _clave = "";
    private bool _fijoForzado;
    private readonly StringBuilder _texto = new();

    /// <summary>Todos los tramos con texto del cuerpo, visibles y ocultos, en orden.</summary>
    public List<GrupoRuns> Grupos { get; } = [];

    /// <summary>Texto que no está en el cuerpo: cuadros de texto, comentarios, notas, encabezados, pies y lo borrado.</summary>
    public List<TramoOculto> OcultosFuera { get; } = [];

    /// <summary>Por qué el documento no sirve como CV de partida, o null si sirve.</summary>
    public string? MotivoNoApto => _motivosNoApto.Count == 0
        ? null
        : $"No vale como CV de partida: {string.Join("; ", _motivosNoApto)}.";

    public RecorridoDocx(WordprocessingDocument documento)
    {
        var principal = documento.MainDocumentPart;
        var cuerpo = principal?.Document?.Body ?? throw new InvalidDataException("El documento no tiene cuerpo.");

        var estilos = principal!.StyleDefinitionsPart?.Styles;
        foreach (var estilo in estilos?.Elements<Style>() ?? [])
        {
            if (estilo.StyleId?.Value is not { } id) continue;
            _estilos.TryAdd(id, estilo);
            if (estilo.Type?.Value == StyleValues.Paragraph && estilo.Default?.Value == true) _estiloParrafoPorDefecto ??= id;
        }
        _formatoPorDefecto = estilos?.DocDefaults?.RunPropertiesDefault?.RunPropertiesBaseStyle;

        if (documento.DocumentType != WordprocessingDocumentType.Document)
            NoApto("no es un documento .docx normal (es una plantilla o lleva macros)");
        if (cuerpo.Descendants<AltChunk>().Any()) NoApto("incrusta otro documento");

        foreach (var parrafo in cuerpo.Descendants<Paragraph>().Where(p => !p.Ancestors<TextBoxContent>().Any()))
        {
            _parrafo = parrafo;
            _numeroParrafo++;
            _numeroTramo = 0;
            Recorrer(parrafo);
            Cerrar();
        }

        var cuadros = cuerpo.Descendants<TextBoxContent>().ToList();
        if (cuadros.Count > 0) NoApto("tiene cuadros de texto");
        // Un cuadro de texto suele ir dos veces (el dibujo nuevo y su versión antigua): cada texto, una vez.
        foreach (var texto in cuadros.SelectMany(TextosDe).Distinct(StringComparer.Ordinal))
            OcultosFuera.Add(new TramoOculto(MotivoOculto.CuadroTexto, texto, null));

        Anotar(MotivoOculto.Comentario, principal.WordprocessingCommentsPart?.Comments);
        foreach (var nota in principal.FootnotesPart?.Footnotes?.Elements<Footnote>() ?? [])
            Anotar(MotivoOculto.NotaAlPie, nota);
        foreach (var nota in principal.EndnotesPart?.Endnotes?.Elements<Endnote>() ?? [])
            Anotar(MotivoOculto.NotaAlFinal, nota);
        foreach (var parte in principal.HeaderParts) Anotar(MotivoOculto.Encabezado, parte.Header);
        foreach (var parte in principal.FooterParts) Anotar(MotivoOculto.PiePagina, parte.Footer);
    }

    private void NoApto(string motivo)
    {
        if (!_motivosNoApto.Contains(motivo)) _motivosNoApto.Add(motivo);
    }

    private void Anotar(MotivoOculto motivo, OpenXmlElement? raiz)
    {
        if (raiz is null) return;
        foreach (var texto in TextosDe(raiz)) OcultosFuera.Add(new TramoOculto(motivo, texto, null));
    }

    /// <summary>El texto de cada párrafo con algo escrito (sin contar el de los párrafos que lleve dentro).</summary>
    private static IEnumerable<string> TextosDe(OpenXmlElement raiz)
    {
        foreach (var parrafo in raiz.Descendants<Paragraph>())
        {
            var texto = string.Concat(parrafo.Descendants()
                .Where(e => e.Ancestors<Paragraph>().First() == parrafo)
                .Select(e => e is DeletedText ? e.InnerText : TextoDe(e)));
            if (!string.IsNullOrWhiteSpace(texto)) yield return texto;
        }
    }

    /// <summary>Lo que un elemento de un run pone en el texto del tramo, o null si no es texto.</summary>
    private static string? TextoDe(OpenXmlElement elemento) => elemento switch
    {
        Text texto => texto.Text,
        TabChar => "\t",
        CarriageReturn => "\n",
        Break salto when EsSaltoDeLinea(salto) => "\n",
        // U+2011, el guion de no separación: así vuelve a quedar igual al escribirlo.
        NoBreakHyphen => "‑",
        _ => null
    };

    private static bool EsSaltoDeLinea(Break salto) => salto.Type is null || salto.Type.Value == BreakValues.TextWrapping;

    /// <summary>¿Es de los elementos que <see cref="EditorDocx"/> quita y vuelve a poner al cambiar el texto?</summary>
    internal static bool EsContenidoDeTexto(OpenXmlElement elemento) =>
        TextoDe(elemento) is not null || elemento is SoftHyphen or LastRenderedPageBreak;

    private void Recorrer(OpenXmlElement contenedor)
    {
        foreach (var hijo in contenedor.ChildElements)
        {
            switch (hijo)
            {
                case Run run:
                    Procesar(run, contenedor);
                    break;
                // No cortan un tramo: Word los mete en medio de una frase al revisar la ortografía o al marcar algo.
                case ParagraphProperties or ProofError or BookmarkStart or BookmarkEnd or PermStart or PermEnd
                    or CommentRangeStart or CommentRangeEnd:
                    break;
                case DeletedRun or MoveFromRun:
                    Cerrar();
                    NoApto("tiene cambios sin aceptar (control de cambios)");
                    var borrado = string.Concat(hijo.Descendants<DeletedText>().Select(t => t.Text));
                    if (!string.IsNullOrWhiteSpace(borrado))
                        OcultosFuera.Add(new TramoOculto(MotivoOculto.Borrado, borrado, null));
                    break;
                case SimpleField campo:
                    Cerrar();
                    RevisarCampo(campo.Instruction?.Value);
                    _camposSimples++;
                    Recorrer(campo);
                    Cerrar();
                    _camposSimples--;
                    break;
                case SdtRun control:
                    Cerrar();
                    if (control.SdtContentRun is { } contenido) Recorrer(contenido);
                    Cerrar();
                    break;
                case Hyperlink or InsertedRun or MoveToRun or CustomXmlRun:
                    if (hijo is InsertedRun or MoveToRun) NoApto("tiene cambios sin aceptar (control de cambios)");
                    Cerrar();
                    Recorrer(hijo);
                    Cerrar();
                    break;
                default:
                    // Otro contenedor con runs dentro (texto de derecha a izquierda, por ejemplo): su texto también se ve.
                    Cerrar();
                    if (hijo.Elements<Run>().Any()) Recorrer(hijo);
                    Cerrar();
                    break;
            }
        }
    }

    private void Procesar(Run run, OpenXmlElement contenedor)
    {
        var texto = new StringBuilder();
        var especial = false;
        var enCampo = _campos.Count > 0 || _camposSimples > 0;
        foreach (var hijo in run.ChildElements)
        {
            if (hijo is RunProperties or SoftHyphen or LastRenderedPageBreak) continue;
            if (TextoDe(hijo) is { } trozo)
            {
                texto.Append(trozo);
                continue;
            }
            especial = true;
            switch (hijo)
            {
                case FieldChar marca when marca.FieldCharType?.Value == FieldCharValues.Begin:
                    _campos.Push(new StringBuilder());
                    break;
                case FieldChar marca when marca.FieldCharType?.Value == FieldCharValues.Separate:
                    RevisarCampoAbierto();
                    break;
                case FieldChar marca when marca.FieldCharType?.Value == FieldCharValues.End:
                    RevisarCampoAbierto();
                    if (_campos.Count > 0) _campos.Pop();
                    break;
                case FieldCode instruccion when _campos.TryPeek(out var abierto):
                    abierto?.Append(instruccion.Text);
                    break;
                case DeletedText:
                    NoApto("tiene cambios sin aceptar (control de cambios)");
                    break;
            }
        }

        if (especial)
        {
            // Un dibujo, un salto de página, una marca de campo o una referencia a una nota: va solo y no se reescribe.
            Cerrar();
            if (texto.Length == 0) return;
            Abrir(contenedor, "", fijoForzado: true);
        }
        else
        {
            // El resultado de un campo (el texto de un enlace, un número de página) tampoco se reescribe.
            var clave = (enCampo ? "campo:" : "") + Clave(run);
            if (_runs is null || _fijoForzado != enCampo || _contenedor != contenedor || _clave != clave)
            {
                Cerrar();
                Abrir(contenedor, clave, fijoForzado: enCampo);
            }
        }
        _runs!.Add(run);
        _texto.Append(texto);
        if (especial) Cerrar();
    }

    private void Abrir(OpenXmlElement contenedor, string clave, bool fijoForzado)
    {
        _runs = [];
        _contenedor = contenedor;
        _clave = clave;
        _fijoForzado = fijoForzado;
        _numeroTramo++;
    }

    private void Cerrar()
    {
        if (_runs is null) return;
        var texto = _texto.ToString();
        if (_runs.Count > 0 && !string.IsNullOrWhiteSpace(texto))
        {
            Grupos.Add(new GrupoRuns($"p{_numeroParrafo}.t{_numeroTramo}", _runs, texto,
                MotivoDeOculto(_runs[0]), _fijoForzado || ReglasTramo.EsFijo(texto)));
        }
        _runs = null;
        _texto.Clear();
    }

    /// <summary>Revisa, una sola vez, la instrucción del campo complejo que está abierto.</summary>
    private void RevisarCampoAbierto()
    {
        if (_campos.Count == 0) return;
        if (_campos.Pop() is { } instruccion) RevisarCampo(instruccion.ToString());
        _campos.Push(null);
    }

    private void RevisarCampo(string? instruccion)
    {
        var nombre = (instruccion ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (CamposConocidos.Contains(nombre)) return;
        var visible = new string(nombre.Where(char.IsAsciiLetterOrDigit).Take(20).ToArray());
        NoApto(visible.Length == 0
            ? "tiene un campo de Word que la app no sabe conservar"
            : $"tiene un campo de Word («{visible.ToUpperInvariant()}») que la app no sabe conservar");
    }

    /// <summary>
    /// El formato de un run como texto, para saber si dos seguidos son del mismo tramo. El idioma y «no revisar la
    /// ortografía» no cuentan: Word los cambia en mitad de una frase y no se ven.
    /// </summary>
    private static string Clave(Run run)
    {
        if (run.RunProperties is not { } formato) return "";
        var copia = (RunProperties)formato.CloneNode(true);
        copia.RemoveAllChildren<Languages>();
        copia.RemoveAllChildren<NoProof>();
        return copia.HasChildren ? copia.OuterXml : "";
    }

    // --- Texto que no se ve ---

    private MotivoOculto? MotivoDeOculto(Run run)
    {
        var cadena = Formatos(run).ToList();
        if (Activo<Vanish>(cadena) || Activo<SpecVanish>(cadena)) return MotivoOculto.MarcadoOculto;

        var tamano = cadena.Select(f => f.GetFirstChild<FontSize>()?.Val?.Value).FirstOrDefault(v => v is not null);
        if (double.TryParse(tamano, NumberStyles.Float, CultureInfo.InvariantCulture, out var mediosPuntos) &&
            mediosPuntos < TamanoMinimo)
            return MotivoOculto.LetraDiminuta;

        // Sin color o con «auto», Word elige uno que contraste con el fondo.
        var color = cadena.Select(f => f.GetFirstChild<Color>()).FirstOrDefault(c => c is not null);
        if (Rgb(color?.Val?.Value) is { } letra && Parecidos(letra, Fondo(cadena)))
            return MotivoOculto.ColorDelFondo;
        return null;
    }

    /// <summary>De dónde sale el formato de un run, de lo más cercano a lo más general.</summary>
    private IEnumerable<OpenXmlElement> Formatos(Run run)
    {
        if (run.RunProperties is { } directo) yield return directo;
        foreach (var estilo in Estilos(run.RunProperties?.RunStyle?.Val?.Value))
            if (estilo.StyleRunProperties is { } formato) yield return formato;
        foreach (var estilo in EstilosDelParrafo())
            if (estilo.StyleRunProperties is { } formato) yield return formato;
        if (_formatoPorDefecto is not null) yield return _formatoPorDefecto;
    }

    private IEnumerable<Style> EstilosDelParrafo() =>
        Estilos(_parrafo.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? _estiloParrafoPorDefecto);

    /// <summary>Un estilo y aquellos en los que se basa.</summary>
    private IEnumerable<Style> Estilos(string? id)
    {
        for (var i = 0; i < MaximoEstilosEncadenados && id is not null && _estilos.TryGetValue(id, out var estilo); i++)
        {
            yield return estilo;
            id = estilo.BasedOn?.Val?.Value;
        }
    }

    private static bool Activo<T>(IEnumerable<OpenXmlElement> cadena) where T : OnOffType =>
        cadena.Select(f => f.GetFirstChild<T>()).FirstOrDefault(e => e is not null) is { } marca &&
        (marca.Val is null || marca.Val.Value);

    /// <summary>
    /// Color que hay detrás de un run: su resaltado o su sombreado, el del párrafo, el de la celda o, si no hay nada,
    /// el blanco de la página. El sombreado que venga de un estilo de tabla no se mira.
    /// </summary>
    private (int R, int G, int B) Fondo(List<OpenXmlElement> cadena)
    {
        foreach (var formato in cadena)
        {
            var resaltado = formato.GetFirstChild<Highlight>()?.Val?.InnerText;
            if (resaltado is not null && ColoresResaltado.TryGetValue(resaltado, out var hex)) return Rgb(hex)!.Value;
            if (Relleno(formato.GetFirstChild<Shading>()) is { } sombreado) return sombreado;
        }
        if (Relleno(_parrafo.ParagraphProperties?.GetFirstChild<Shading>()) is { } delParrafo) return delParrafo;
        foreach (var estilo in EstilosDelParrafo())
            if (Relleno(estilo.StyleParagraphProperties?.GetFirstChild<Shading>()) is { } delEstilo) return delEstilo;
        foreach (var celda in _parrafo.Ancestors<TableCell>())
            if (Relleno(celda.TableCellProperties?.GetFirstChild<Shading>()) is { } deLaCelda) return deLaCelda;
        return (255, 255, 255);
    }

    private static (int R, int G, int B)? Relleno(Shading? sombreado)
    {
        if (sombreado is null) return null;
        return sombreado.Val?.Value == ShadingPatternValues.Solid
            ? Rgb(sombreado.Color?.Value) ?? (0, 0, 0)
            : Rgb(sombreado.Fill?.Value);
    }

    private static (int R, int G, int B)? Rgb(string? hex) =>
        hex is { Length: 6 } && int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var valor)
            ? (valor >> 16, (valor >> 8) & 0xFF, valor & 0xFF)
            : null;

    private static bool Parecidos((int R, int G, int B) a, (int R, int G, int B) b) =>
        Math.Abs(a.R - b.R) <= DiferenciaColor && Math.Abs(a.G - b.G) <= DiferenciaColor && Math.Abs(a.B - b.B) <= DiferenciaColor;
}
