using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Documentos;

/// <summary>
/// Decide si el texto de un run se ve al abrir el documento. Funciona como una lista blanca: un run es visible solo si
/// todo su formato (el suyo y el de los estilos de carácter, de párrafo y de tabla de los que hereda) es de lo que
/// esta clase sabe interpretar; ante la duda, se da por oculto y no se manda a Claude.
/// <para>
/// No ve lo que depende de la maquetación: un texto tapado por una imagen o por otra forma, fuera de la página por una
/// sangría o una tabla colocada a mano, o recortado por un marco. Eso solo lo caza quien mire el PDF.
/// </para>
/// </summary>
internal sealed class VisibilidadDocx
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string W14 = "http://schemas.microsoft.com/office/word/2010/wordml";

    /// <summary>Medios puntos: por debajo de 4 pt la letra no se lee.</summary>
    private const double TamanoMinimo = 8;

    /// <summary>Lo que ocupa un superíndice o un subíndice respecto al tamaño de la letra.</summary>
    private const double EscalaIndice = 0.6;

    /// <summary>Por debajo de este porcentaje de ancho (<c>w:w</c>) las letras quedan en una raya.</summary>
    private const int AnchoMinimo = 20;

    /// <summary>Espacio entre letras (<c>w:spacing</c>, en veinteavos de punto): tan negativo las monta unas sobre otras.</summary>
    private const int EspaciadoMinimo = -40;

    /// <summary>Veinteavos de punto: un renglón o una fila de alto exacto por debajo de 4 pt recorta el texto.</summary>
    private const int AltoMinimo = 80;

    /// <summary>
    /// Contraste (el de WCAG, de 1 a 21) por debajo del cual la letra no se distingue del fondo. El gris D9D9D9 de Word
    /// («Blanco, fondo 1, oscuro 15 %») da 1,41 sobre blanco y se ve; E6E6E6 da 1,25 y ya casi no.
    /// </summary>
    private const double ContrasteMinimo = 1.35;

    private const int MaximoEstilosEncadenados = 20;

    /// <summary>
    /// Formatos condicionales que cambian algo (colores, tamaños) y pueden tocar a la vez a un párrafo. Se prueban todas
    /// sus combinaciones: 2^5 como mucho. Los estilos de tabla de Word no pasan de cuatro.
    /// </summary>
    private const int MaximoCondicionales = 5;

    /// <summary>
    /// Evaluaciones de un run con una combinación de formatos condicionales en todo el documento. Un CV normal no pasa
    /// de unos pocos miles; un archivo hecho para tener ocupado el proceso, sí. Al pasarlo, lo que queda es dudoso.
    /// </summary>
    public const int MaximoEvaluaciones = 200_000;

    // Formato de carácter que se sabe interpretar. Los efectos que solo añaden algo alrededor de la letra (sombra, brillo,
    // reflejo) no la esconden; fuera quedan, a propósito, los que cambian la letra misma («outline», «emboss»,
    // «imprint», «w14:textFill», «w14:textOutline») y lo que no se conozca: con cualquiera de ellos el texto se da por oculto.
    private static readonly HashSet<string> FormatoConocido = new(StringComparer.Ordinal)
    {
        "rStyle", "rFonts", "b", "bCs", "i", "iCs", "caps", "smallCaps", "strike", "dstrike", "noProof", "snapToGrid",
        "vanish", "specVanish", "webHidden", "color", "spacing", "w", "kern", "position", "sz", "szCs", "highlight",
        "u", "bdr", "shd", "fitText", "vertAlign", "rtl", "cs", "em", "lang", "eastAsianLayout", "shadow"
    };

    private static readonly HashSet<string> FormatoConocido2010 = new(StringComparer.Ordinal)
    {
        "ligatures", "numForm", "numSpacing", "stylisticSets", "cntxtAlts", "shadow", "glow", "reflection"
    };

    // Lo que un formato condicional de un estilo de tabla (cabecera, bandas…) puede llevar sin que haga falta saber a
    // qué celdas se aplica, porque no esconde nada: negrita, cursiva, mayúsculas, subrayado, sombra, bordes y alineación.
    private static readonly HashSet<string> CondicionalInofensivo = new(StringComparer.Ordinal)
    {
        "rPr", "pPr", "tblPr", "trPr", "tcPr", "b", "bCs", "i", "iCs", "caps", "smallCaps", "u", "shadow", "rFonts",
        "jc", "vAlign", "tcBorders", "top", "left", "bottom", "right", "start", "end", "insideH", "insideV"
    };

    // Orden en que Word aplica los formatos condicionales de un estilo de tabla: el de después manda.
    private static readonly string[] OrdenCondicional =
    [
        "wholeTable", "band1Vert", "band2Vert", "band1Horz", "band2Horz", "firstRow", "lastRow", "firstCol", "lastCol",
        "nwCell", "neCell", "swCell", "seCell"
    ];

    private static readonly Dictionary<string, string> ColoresResaltado = new(StringComparer.Ordinal)
    {
        ["yellow"] = "FFFF00", ["green"] = "00FF00", ["cyan"] = "00FFFF", ["magenta"] = "FF00FF",
        ["blue"] = "0000FF", ["red"] = "FF0000", ["darkBlue"] = "000080", ["darkCyan"] = "008080",
        ["darkGreen"] = "008000", ["darkMagenta"] = "800080", ["darkRed"] = "800000", ["darkYellow"] = "808000",
        ["darkGray"] = "808080", ["lightGray"] = "C0C0C0", ["black"] = "000000", ["white"] = "FFFFFF"
    };

    private static readonly Dictionary<string, string> NombresTema = new(StringComparer.Ordinal)
    {
        ["light1"] = "lt1", ["dark1"] = "dk1", ["light2"] = "lt2", ["dark2"] = "dk2",
        ["hyperlink"] = "hlink", ["followedHyperlink"] = "folHlink"
    };

    private readonly record struct Rgb(int R, int G, int B);

    /// <summary>Un fondo: sin definir (se sigue buscando más afuera), de un color, o definido pero imposible de saber.</summary>
    private readonly record struct Relleno(bool Definido, Rgb? Color);

    /// <summary>
    /// Los formatos condicionales del estilo de una tabla que pueden tocar a sus celdas y cambian algo, de más a menos
    /// prioritario. Dudosa si alguno lleva algo que no se sabe interpretar.
    /// </summary>
    private sealed record Condicionales(bool Dudosa, List<TableStyleProperties> Posibles);

    private readonly Dictionary<string, Style> _estilos = new(StringComparer.Ordinal);
    private readonly string? _estiloParrafoPorDefecto;
    private readonly string? _estiloTablaPorDefecto;
    private readonly OpenXmlElement? _formatoPorDefecto;
    private readonly Dictionary<string, Rgb> _tema = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _mapaTema = new(StringComparer.Ordinal)
    {
        ["background1"] = "light1", ["text1"] = "dark1", ["background2"] = "light2", ["text2"] = "dark2"
    };
    private readonly Dictionary<Table, Condicionales> _condicionales = [];
    private readonly Dictionary<Table, int> _numerosTabla = [];

    // Lo ya decidido, por contexto del párrafo y formato del run: los runs con el mismo formato en el mismo sitio se
    // ven igual. Con el presupuesto, deja acotado el trabajo de un documento con muchas tablas o muchos formatos.
    private readonly Dictionary<(string Contexto, string Formato), MotivoOculto?> _decididos = [];
    private string _contexto = "";
    private int _evaluaciones;

    // Fondos posibles de la página: el blanco del papel y, si el documento declara un color de página, también ese
    // (Word solo lo enseña a veces). Null si lo declara y no se puede saber cuál es.
    private readonly List<Rgb>? _fondosPagina;

    private Paragraph _parrafo = null!;

    // Lo del párrafo que se consulta con cada run, leído una vez: si el párrafo no tiene «w:pPr», OpenXml recorre
    // todos sus hijos para saberlo, y con miles de runs eso es lo que más tarda.
    private ParagraphProperties? _formatoParrafo;
    private List<Style> _estilosParrafo = [];
    private List<Table> _tablas = [];

    // Cada combinación de formatos condicionales que puede tocar al párrafo actual: un run se ve si se ve con todas.
    private List<HashSet<TableStyleProperties>> _escenarios = [[]];

    /// <summary>¿Se ha acabado el presupuesto de <see cref="MaximoEvaluaciones"/>? Desde entonces todo run es dudoso.</summary>
    public bool SinPresupuesto { get; private set; }

    public VisibilidadDocx(MainDocumentPart principal)
    {
        var estilos = principal.StyleDefinitionsPart?.Styles;
        foreach (var estilo in estilos?.Elements<Style>() ?? [])
        {
            if (estilo.StyleId?.Value is not { } id) continue;
            _estilos.TryAdd(id, estilo);
            if (!Activo(estilo.Default?.InnerText)) continue;
            if (estilo.Type?.InnerText == "paragraph") _estiloParrafoPorDefecto ??= id;
            if (estilo.Type?.InnerText == "table") _estiloTablaPorDefecto ??= id;
        }
        _formatoPorDefecto = estilos?.DocDefaults?.RunPropertiesDefault?.RunPropertiesBaseStyle;

        foreach (var color in principal.ThemePart?.Theme?.ThemeElements?.ColorScheme?.ChildElements ?? [])
        {
            // «srgbClr» lleva el color en «val»; «sysClr» (el negro y el blanco de Windows), en «lastClr».
            var atributos = color.FirstChild?.GetAttributes() ?? [];
            var valor = atributos.FirstOrDefault(a => a.LocalName == "lastClr").Value ?? atributos.FirstOrDefault(a => a.LocalName == "val").Value;
            if (Hex(valor) is { } rgb) _tema.TryAdd(color.LocalName, rgb);
        }
        if (principal.DocumentSettingsPart?.Settings?.GetFirstChild<ColorSchemeMapping>() is { } mapa)
        {
            foreach (var atributo in mapa.GetAttributes())
            {
                var clave = atributo.LocalName switch { "bg1" => "background1", "t1" => "text1", "bg2" => "background2", "t2" => "text2", _ => null };
                if (clave is not null && atributo.Value is not null) _mapaTema[clave] = atributo.Value;
            }
        }

        List<Rgb>? fondos = [new Rgb(255, 255, 255)];
        if (principal.Document?.GetFirstChild<DocumentBackground>() is { } pagina)
        {
            var color = pagina.ThemeColor is not null
                ? ColorTema(pagina.ThemeColor.InnerText, pagina.ThemeTint?.Value, pagina.ThemeShade?.Value)
                : pagina.Color?.Value is null or "auto" ? new Rgb(255, 255, 255) : Hex(pagina.Color.Value);
            if (color is { } rgb) fondos.Add(rgb);
            else fondos = null;
        }
        _fondosPagina = fondos;
    }

    /// <summary>
    /// Fija el párrafo del que son los runs que se pregunten después y dice si el párrafo entero no se ve: está en una
    /// fila oculta o borrada, en una fila o un renglón sin altura, o en una tabla con un estilo cuyo formato condicional
    /// (cabecera, bandas) lleva algo que no se sabe interpretar.
    /// </summary>
    public MotivoOculto? Parrafo(Paragraph parrafo)
    {
        _parrafo = parrafo;
        _formatoParrafo = parrafo.ParagraphProperties;
        _estilosParrafo = [.. Estilos(_formatoParrafo?.ParagraphStyleId?.Val?.Value, _estiloParrafoPorDefecto)];
        _tablas = [.. parrafo.Ancestors<Table>()];
        _escenarios = [[]];
        _contexto = Contexto(parrafo);

        foreach (var fila in parrafo.Ancestors<TableRow>())
        {
            var propiedades = fila.TableRowProperties;
            if (propiedades?.ChildElements.Any(p => p.LocalName is "hidden" or "del") == true) return MotivoOculto.MarcadoOculto;
            if (propiedades?.GetFirstChild<TableRowHeight>() is { } alto && alto.HeightType?.InnerText == "exact" &&
                !(Entero(alto.Val?.InnerText) >= AltoMinimo))
                return MotivoOculto.SinAltura;
        }

        var interlineado = new[] { _formatoParrafo?.GetFirstChild<SpacingBetweenLines>() }
            .Concat(EstilosDelParrafo().Select(e => e.StyleParagraphProperties?.GetFirstChild<SpacingBetweenLines>()))
            .FirstOrDefault(s => s?.Line is not null);
        if (interlineado is not null && interlineado.LineRule?.InnerText == "exact" && !(Entero(interlineado.Line?.InnerText) >= AltoMinimo))
            return MotivoOculto.SinAltura;

        // No se sabe qué celdas son cabecera, banda o esquina: se prueban todas las combinaciones de lo que cambia algo.
        var posibles = new List<TableStyleProperties>();
        foreach (var tabla in _tablas)
        {
            var condicionales = CondicionalesDe(tabla);
            if (condicionales.Dudosa) return MotivoOculto.FormatoDudoso;
            posibles.AddRange(condicionales.Posibles);
        }
        if (posibles.Count > MaximoCondicionales) return MotivoOculto.FormatoDudoso;
        _escenarios = [.. Enumerable.Range(0, 1 << posibles.Count).Select(mascara => posibles.Where((_, i) => (mascara & (1 << i)) != 0).ToHashSet())];
        return null;
    }

    /// <summary>
    /// Por qué no se ve el texto de un run del párrafo actual, o null si se ve. En una tabla con formato condicional,
    /// tiene que verse en la cabecera, en las bandas y fuera de ellas: con cada combinación, su letra y su fondo.
    /// </summary>
    public MotivoOculto? Run(Run run)
    {
        var clave = (_contexto, run.RunProperties?.OuterXml ?? "");
        if (_decididos.TryGetValue(clave, out var decidido)) return decidido;
        if (_evaluaciones + _escenarios.Count > MaximoEvaluaciones)
        {
            SinPresupuesto = true;
            return MotivoOculto.FormatoDudoso;
        }

        MotivoOculto? motivo = null;
        foreach (var activos in _escenarios)
        {
            _evaluaciones++;
            if ((motivo = RunCon(run, activos)) is not null) break;
        }
        return _decididos[clave] = motivo;
    }

    /// <summary>
    /// Lo que del párrafo cuenta para ver un run: su estilo, su sombreado y el de las celdas y filas en las que está, y
    /// las tablas (cada una con su número, porque su estilo y sus opciones deciden los formatos condicionales). Cada
    /// trozo va con su largo delante: el nombre de un estilo es texto libre, y sin eso un párrafo podría llamar a su
    /// estilo como la clave de otro y heredar lo que se decidió para aquel.
    /// </summary>
    private string Contexto(Paragraph parrafo)
    {
        var clave = new System.Text.StringBuilder();
        Anadir("e", _formatoParrafo?.ParagraphStyleId?.Val?.Value);
        Anadir("s", _formatoParrafo?.GetFirstChild<Shading>()?.OuterXml);
        foreach (var contenedor in parrafo.Ancestors())
        {
            switch (contenedor)
            {
                case TableCell celda:
                    Anadir("c", celda.TableCellProperties?.GetFirstChild<Shading>()?.OuterXml);
                    break;
                case TableRow fila:
                    Anadir("f", fila.TablePropertyExceptions?.GetFirstChild<Shading>()?.OuterXml);
                    break;
                case Table tabla:
                    Anadir("t", NumeroTabla(tabla).ToString(CultureInfo.InvariantCulture));
                    break;
            }
        }
        return clave.ToString();

        void Anadir(string tipo, string? valor) =>
            clave.Append(tipo).Append(valor is null ? "-" : valor.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(valor);
    }

    private int NumeroTabla(Table tabla)
    {
        if (!_numerosTabla.TryGetValue(tabla, out var numero)) _numerosTabla[tabla] = numero = _numerosTabla.Count;
        return numero;
    }

    private MotivoOculto? RunCon(Run run, HashSet<TableStyleProperties> activos)
    {
        var estilos = FormatosDeEstilos(run, activos).ToList();
        List<OpenXmlElement> cadena = run.RunProperties is { } directo ? [directo, .. estilos] : estilos;

        if (Marcado<Vanish>(run, estilos) || Marcado<SpecVanish>(run, estilos)) return MotivoOculto.MarcadoOculto;
        if (cadena.Any(f => f.ChildElements.Any(p => !EsFormatoConocido(p) && !EsCondicionalInofensivo(p)))) return MotivoOculto.FormatoDudoso;

        // Tamaño: el normal y el de las escrituras complejas (árabe, hebreo), que es el que vale si el run se marca así.
        var indice = Primero<VerticalTextAlignment>(cadena)?.Val?.InnerText is "superscript" or "subscript" ? EscalaIndice : 1;
        foreach (var tamano in new[] { Primero<FontSize>(cadena)?.Val?.InnerText, Primero<FontSizeComplexScript>(cadena)?.Val?.InnerText })
        {
            if (tamano is null) continue;
            if (!double.TryParse(tamano, NumberStyles.Float, CultureInfo.InvariantCulture, out var mediosPuntos)) return MotivoOculto.FormatoDudoso;
            if (mediosPuntos * indice < TamanoMinimo) return MotivoOculto.LetraDiminuta;
        }

        if (cadena.Any(f => f.GetFirstChild<FitText>() is not null)) return MotivoOculto.LetraComprimida;
        if (Primero<CharacterScale>(cadena) is { } ancho && !(Entero(ancho.Val?.InnerText) >= AnchoMinimo)) return MotivoOculto.LetraComprimida;
        if (Primero<Spacing>(cadena) is { } espaciado && !(Entero(espaciado.Val?.InnerText) > EspaciadoMinimo)) return MotivoOculto.LetraComprimida;

        // Sin color o con «auto», Word elige uno que contraste con el fondo.
        if (Primero<Color>(cadena) is not { } color) return null;
        Rgb? letra;
        if (color.ThemeColor is not null) letra = ColorTema(color.ThemeColor.InnerText, color.ThemeTint?.Value, color.ThemeShade?.Value);
        else if (color.Val?.Value is null or "auto") return null;
        else letra = Hex(color.Val.Value);

        if (letra is null || Fondos(cadena, activos) is not { } fondos) return MotivoOculto.FormatoDudoso;
        return fondos.Any(f => Contraste(letra.Value, f) < ContrasteMinimo) ? MotivoOculto.ColorDelFondo : null;
    }

    // --- De dónde sale el formato ---

    /// <summary>
    /// El formato que un run hereda, de lo más cercano a lo más general: su estilo de carácter, el del párrafo, el de
    /// las tablas en las que está (primero los formatos condicionales <paramref name="activos"/>) y los valores por
    /// defecto del documento.
    /// </summary>
    private IEnumerable<OpenXmlElement> FormatosDeEstilos(Run run, HashSet<TableStyleProperties> activos)
    {
        foreach (var estilo in Estilos(run.RunProperties?.RunStyle?.Val?.Value, null))
            if (estilo.StyleRunProperties is { } formato) yield return formato;
        foreach (var estilo in EstilosDelParrafo())
            if (estilo.StyleRunProperties is { } formato) yield return formato;
        foreach (var tabla in _tablas)
        {
            foreach (var condicional in CondicionalesDe(tabla).Posibles.Where(activos.Contains))
                if (Hijo(condicional, "rPr") is { } formato) yield return formato;
            foreach (var estilo in EstilosDeTabla(tabla))
                if (estilo.StyleRunProperties is { } formato) yield return formato;
        }
        if (_formatoPorDefecto is not null) yield return _formatoPorDefecto;
    }

    private List<Style> EstilosDelParrafo() => _estilosParrafo;

    private IEnumerable<Style> EstilosDeTabla(Table tabla) =>
        Estilos(tabla.GetFirstChild<TableProperties>()?.TableStyle?.Val?.Value, _estiloTablaPorDefecto);

    /// <summary>Un estilo y aquellos en los que se basa. Si no existe, vale el estilo por defecto, como hace Word.</summary>
    private IEnumerable<Style> Estilos(string? id, string? porDefecto)
    {
        if (id is null || !_estilos.ContainsKey(id)) id = porDefecto;
        for (var i = 0; i < MaximoEstilosEncadenados && id is not null && _estilos.TryGetValue(id, out var estilo); i++)
        {
            yield return estilo;
            id = estilo.BasedOn?.Val?.Value;
        }
    }

    /// <summary>
    /// Los formatos condicionales del estilo de la tabla, sin los que la tabla apaga (<c>w:tblLook</c>: sin cabecera,
    /// sin bandas…) ni los que no cambian nada que importe. Lo que lleven en la letra (color, tamaño) se mira como el
    /// resto del formato del run; en la celda solo se sabe interpretar el sombreado.
    /// </summary>
    private Condicionales CondicionalesDe(Table tabla)
    {
        if (_condicionales.TryGetValue(tabla, out var hechas)) return hechas;
        var estilos = EstilosDeTabla(tabla).ToList();
        var aplicables = estilos.SelectMany(e => e.Elements<TableStyleProperties>())
            .Where(c => c.Type?.InnerText is not { } tipo || PuedeAplicarse(tabla, tipo))
            .ToList();
        var dudosa = aplicables.Any(c => !OrdenCondicional.Contains(c.Type?.InnerText) || c.Descendants().Any(d => !PermitidoEnCondicional(d)));
        // De más a menos prioritario: el que Word aplica después y, del mismo tipo, el del estilo derivado.
        List<TableStyleProperties> posibles = dudosa
            ? []
            : [.. Enumerable.Reverse(OrdenCondicional).SelectMany(t => aplicables.Where(c => c.Type!.InnerText == t)).Where(CambiaAlgo)];
        return _condicionales[tabla] = new Condicionales(dudosa, posibles);
    }

    /// <summary>
    /// ¿Puede tocar a alguna celda un formato condicional de este tipo? Solo se descarta lo que la tabla apaga sin
    /// dudas: si una fila cambia sus opciones (<c>w:tblPrEx</c>) o no las dice, vale todo.
    /// </summary>
    private static bool PuedeAplicarse(Table tabla, string tipo)
    {
        var opciones = tabla.Elements<TableRow>().Any(f => f.TablePropertyExceptions?.GetFirstChild<TableLook>() is not null)
            ? null
            : tabla.GetFirstChild<TableProperties>()?.GetFirstChild<TableLook>();
        bool Apagada(string nombre, int bit) => Opcion(opciones, nombre, bit) == false;
        bool Encendida(string nombre, int bit) => Opcion(opciones, nombre, bit) == true;
        bool Cabecera() => !Apagada("firstRow", 0x20);
        bool Final() => !Apagada("lastRow", 0x40);
        bool Primera() => !Apagada("firstColumn", 0x80);
        bool Ultima() => !Apagada("lastColumn", 0x100);

        return tipo switch
        {
            "firstRow" => Cabecera(),
            "lastRow" => Final(),
            "firstCol" => Primera(),
            "lastCol" => Ultima(),
            "band1Horz" or "band2Horz" => !Encendida("noHBand", 0x200),
            "band1Vert" or "band2Vert" => !Encendida("noVBand", 0x400),
            "nwCell" => Cabecera() && Primera(),
            "neCell" => Cabecera() && Ultima(),
            "swCell" => Final() && Primera(),
            "seCell" => Final() && Ultima(),
            _ => true
        };
    }

    /// <summary>Una opción de <c>w:tblLook</c>: por su nombre o, si no está, por su bit de <c>w:val</c>. Null si no se sabe.</summary>
    /// <remarks>
    /// Si el atributo y el bit dicen cosas distintas, no se sabe cuál lee Word: null, y el formato condicional cuenta
    /// como posible (la cabecera, encendida; «sin bandas», apagado).
    /// </remarks>
    private static bool? Opcion(TableLook? opciones, string nombre, int bit)
    {
        if (opciones is null) return null;
        var atributos = opciones.GetAttributes();
        bool? porNombre = atributos.FirstOrDefault(a => a.LocalName == nombre).Value is { } valor ? Activo(valor) : null;
        bool? porBit = int.TryParse(atributos.FirstOrDefault(a => a.LocalName == "val").Value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var bits)
            ? (bits & bit) != 0
            : null;
        return porNombre is null ? porBit : porBit is null || porBit == porNombre ? porNombre : null;
    }

    /// <summary>
    /// En un formato condicional vale lo que no esconde nada, el formato de letra que se sabe interpretar (se mira
    /// después, run a run) y el sombreado de la celda. Un estilo de carácter dentro no, porque no se sigue.
    /// </summary>
    private static bool PermitidoEnCondicional(OpenXmlElement elemento)
    {
        if (EsCondicionalInofensivo(elemento)) return true;
        if (elemento.Parent?.LocalName == "rPr" && elemento.Parent.Parent is TableStyleProperties)
            return elemento.LocalName != "rStyle" && EsFormatoConocido(elemento);
        return elemento.NamespaceUri == W && elemento.LocalName == "shd" && elemento.Parent?.LocalName == "tcPr";
    }

    private static bool EsCondicionalInofensivo(OpenXmlElement elemento) =>
        elemento.NamespaceUri == W && CondicionalInofensivo.Contains(elemento.LocalName) && elemento.Ancestors<TableStyleProperties>().Any();

    private static bool CambiaAlgo(TableStyleProperties condicional) => condicional.Descendants().Any(d => !EsCondicionalInofensivo(d));

    private static OpenXmlElement? Hijo(OpenXmlElement elemento, string nombre) =>
        elemento.ChildElements.FirstOrDefault(h => h.NamespaceUri == W && h.LocalName == nombre);

    private static bool EsFormatoConocido(OpenXmlElement propiedad) => propiedad.NamespaceUri switch
    {
        W => FormatoConocido.Contains(propiedad.LocalName),
        W14 => FormatoConocido2010.Contains(propiedad.LocalName),
        _ => false
    };

    private static T? Primero<T>(IEnumerable<OpenXmlElement> cadena) where T : OpenXmlElement =>
        cadena.Select(f => f.GetFirstChild<T>()).FirstOrDefault(e => e is not null);

    /// <summary>
    /// «Oculto» es de las propiedades que se suman entre estilos (dos estilos que la activan se anulan). Para no
    /// depender de esa cuenta: lo que diga el run manda y, si no dice nada, basta con que la active un estilo.
    /// </summary>
    private static bool Marcado<T>(Run run, List<OpenXmlElement> estilos) where T : OnOffType =>
        run.RunProperties?.GetFirstChild<T>() is { } directo
            ? Activo(directo.Val?.InnerText, sinValor: true)
            : estilos.Any(f => f.GetFirstChild<T>() is { } marca && Activo(marca.Val?.InnerText, sinValor: true));

    /// <summary>Todo lo que no sea un «no» claro cuenta como activado.</summary>
    private static bool Activo(string? valor, bool sinValor = false) =>
        valor is null ? sinValor : valor is not ("0" or "false" or "off");

    private static int? Entero(string? valor) =>
        int.TryParse(valor, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var entero) ? entero : null;

    // --- Colores ---

    /// <summary>
    /// Los colores que puede haber detrás de un run: su resaltado o su sombreado, el del párrafo, el de la celda, la
    /// fila o la tabla (y su estilo, con los formatos condicionales <paramref name="activos"/>) o, si no hay nada, los
    /// de la página. Null si hay un fondo y no se sabe cuál es.
    /// </summary>
    private List<Rgb>? Fondos(List<OpenXmlElement> cadena, HashSet<TableStyleProperties> activos)
    {
        IEnumerable<Relleno> Candidatos()
        {
            foreach (var formato in cadena)
            {
                var resaltado = formato.GetFirstChild<Highlight>()?.Val?.InnerText;
                if (resaltado is not null and not "none")
                    yield return new Relleno(true, ColoresResaltado.TryGetValue(resaltado, out var hex) ? Hex(hex) : null);
                yield return DeSombreado(formato.GetFirstChild<Shading>());
            }
            yield return DeSombreado(_formatoParrafo?.GetFirstChild<Shading>());
            foreach (var estilo in EstilosDelParrafo())
                yield return DeSombreado(estilo.StyleParagraphProperties?.GetFirstChild<Shading>());
            foreach (var contenedor in _parrafo.Ancestors())
            {
                switch (contenedor)
                {
                    case TableCell celda:
                        yield return DeSombreado(celda.TableCellProperties?.GetFirstChild<Shading>());
                        break;
                    case TableRow fila:
                        yield return DeSombreado(fila.TablePropertyExceptions?.GetFirstChild<Shading>());
                        break;
                    case Table tabla:
                        foreach (var condicional in CondicionalesDe(tabla).Posibles.Where(activos.Contains))
                            yield return DeSombreado(Hijo(condicional, "tcPr")?.GetFirstChild<Shading>());
                        yield return DeSombreado(tabla.GetFirstChild<TableProperties>()?.GetFirstChild<Shading>());
                        foreach (var propiedades in EstilosDeTabla(tabla).SelectMany(e => e.ChildElements).Where(p => p.LocalName is "tcPr" or "tblPr"))
                            yield return DeSombreado(propiedades.GetFirstChild<Shading>());
                        break;
                }
            }
        }

        var fondo = Candidatos().FirstOrDefault(r => r.Definido);
        if (!fondo.Definido) return _fondosPagina;
        return fondo.Color is { } color ? [color] : null;
    }

    private Relleno DeSombreado(Shading? sombreado)
    {
        if (sombreado is null) return default;
        switch (sombreado.Val?.InnerText)
        {
            case null or "clear" or "nil":
                if (sombreado.ThemeFill is not null)
                    return new Relleno(true, ColorTema(sombreado.ThemeFill.InnerText, sombreado.ThemeFillTint?.Value, sombreado.ThemeFillShade?.Value));
                return sombreado.Fill?.Value is null or "auto" ? default : new Relleno(true, Hex(sombreado.Fill.Value));
            case "solid":
                if (sombreado.ThemeColor is not null)
                    return new Relleno(true, ColorTema(sombreado.ThemeColor.InnerText, sombreado.ThemeTint?.Value, sombreado.ThemeShade?.Value));
                return new Relleno(true, sombreado.Color?.Value is null or "auto" ? new Rgb(0, 0, 0) : Hex(sombreado.Color.Value));
            default:
                // Una trama (rayas, puntos): mezcla dos colores y no se sabe cuál queda detrás de cada letra.
                return new Relleno(true, null);
        }
    }

    /// <summary>
    /// Un color del tema del documento, con su tinte (hacia el blanco) o su sombra (hacia el negro). Null si el tema
    /// no lo tiene o no se entiende: quien lo use lo da por dudoso.
    /// </summary>
    private Rgb? ColorTema(string? nombre, string? tinte, string? sombra)
    {
        if (nombre is null) return null;
        if (_mapaTema.TryGetValue(nombre, out var mapeado)) nombre = mapeado;
        if (NombresTema.TryGetValue(nombre, out var corto)) nombre = corto;
        if (!_tema.TryGetValue(nombre, out var color)) return null;

        if (tinte is not null)
        {
            if (!byte.TryParse(tinte, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var t)) return null;
            color = new Rgb(Tinte(color.R, t), Tinte(color.G, t), Tinte(color.B, t));
        }
        if (sombra is not null)
        {
            if (!byte.TryParse(sombra, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var s)) return null;
            color = new Rgb(color.R * s / 255, color.G * s / 255, color.B * s / 255);
        }
        return color;

        static int Tinte(int canal, int tinte) => canal + (255 - canal) * (255 - tinte) / 255;
    }

    private static Rgb? Hex(string? hex) =>
        hex is { Length: 6 } && int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var valor)
            ? new Rgb(valor >> 16, (valor >> 8) & 0xFF, valor & 0xFF)
            : null;

    private static double Contraste(Rgb a, Rgb b)
    {
        var (clara, oscura) = (Math.Max(Luz(a), Luz(b)), Math.Min(Luz(a), Luz(b)));
        return (clara + 0.05) / (oscura + 0.05);

        static double Luz(Rgb color) => 0.2126 * Canal(color.R) + 0.7152 * Canal(color.G) + 0.0722 * Canal(color.B);
        static double Canal(int valor)
        {
            var v = valor / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
    }
}
