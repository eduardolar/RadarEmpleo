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

    /// <summary>Contraste (el de WCAG, de 1 a 21) por debajo del cual la letra no se distingue del fondo.</summary>
    private const double ContrasteMinimo = 1.5;

    private const int MaximoEstilosEncadenados = 20;

    // Formato de carácter que se sabe interpretar. Fuera quedan, a propósito, los efectos («outline», «emboss»,
    // «w14:textFill»…) y lo que no se conozca: con cualquiera de ellos el texto se da por oculto.
    private static readonly HashSet<string> FormatoConocido = new(StringComparer.Ordinal)
    {
        "rStyle", "rFonts", "b", "bCs", "i", "iCs", "caps", "smallCaps", "strike", "dstrike", "noProof", "snapToGrid",
        "vanish", "specVanish", "webHidden", "color", "spacing", "w", "kern", "position", "sz", "szCs", "highlight",
        "u", "bdr", "shd", "fitText", "vertAlign", "rtl", "cs", "em", "lang", "eastAsianLayout"
    };

    private static readonly HashSet<string> FormatoConocido2010 = new(StringComparer.Ordinal)
    {
        "ligatures", "numForm", "numSpacing", "stylisticSets", "cntxtAlts"
    };

    // Lo único que un formato condicional de un estilo de tabla (cabecera, bandas…) puede llevar sin que haga falta
    // saber a qué celdas se aplica: negrita, cursiva, bordes y alineación.
    private static readonly HashSet<string> CondicionalInofensivo = new(StringComparer.Ordinal)
    {
        "rPr", "pPr", "tblPr", "trPr", "tcPr", "b", "bCs", "i", "iCs", "rFonts", "jc", "vAlign", "tcBorders",
        "top", "left", "bottom", "right", "start", "end", "insideH", "insideV"
    };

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

    private readonly Dictionary<string, Style> _estilos = new(StringComparer.Ordinal);
    private readonly string? _estiloParrafoPorDefecto;
    private readonly string? _estiloTablaPorDefecto;
    private readonly OpenXmlElement? _formatoPorDefecto;
    private readonly Dictionary<string, Rgb> _tema = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _mapaTema = new(StringComparer.Ordinal)
    {
        ["background1"] = "light1", ["text1"] = "dark1", ["background2"] = "light2", ["text2"] = "dark2"
    };
    private readonly Dictionary<Table, bool> _tablasDudosas = [];

    // Fondos posibles de la página: el blanco del papel y, si el documento declara un color de página, también ese
    // (Word solo lo enseña a veces). Null si lo declara y no se puede saber cuál es.
    private readonly List<Rgb>? _fondosPagina;

    private Paragraph _parrafo = null!;
    private List<Table> _tablas = [];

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
    /// (cabecera, bandas) cambia colores o tamaños y no se sabe a qué celdas toca.
    /// </summary>
    public MotivoOculto? Parrafo(Paragraph parrafo)
    {
        _parrafo = parrafo;
        _tablas = [.. parrafo.Ancestors<Table>()];

        foreach (var fila in parrafo.Ancestors<TableRow>())
        {
            var propiedades = fila.TableRowProperties;
            if (propiedades?.ChildElements.Any(p => p.LocalName is "hidden" or "del") == true) return MotivoOculto.MarcadoOculto;
            if (propiedades?.GetFirstChild<TableRowHeight>() is { } alto && alto.HeightType?.InnerText == "exact" &&
                !(Entero(alto.Val?.InnerText) >= AltoMinimo))
                return MotivoOculto.SinAltura;
        }

        var interlineado = new[] { parrafo.ParagraphProperties?.GetFirstChild<SpacingBetweenLines>() }
            .Concat(EstilosDelParrafo().Select(e => e.StyleParagraphProperties?.GetFirstChild<SpacingBetweenLines>()))
            .FirstOrDefault(s => s?.Line is not null);
        if (interlineado is not null && interlineado.LineRule?.InnerText == "exact" && !(Entero(interlineado.Line?.InnerText) >= AltoMinimo))
            return MotivoOculto.SinAltura;

        return _tablas.Any(EsTablaDudosa) ? MotivoOculto.FormatoDudoso : null;
    }

    /// <summary>Por qué no se ve el texto de un run del párrafo actual, o null si se ve.</summary>
    public MotivoOculto? Run(Run run)
    {
        var estilos = FormatosDeEstilos(run).ToList();
        List<OpenXmlElement> cadena = run.RunProperties is { } directo ? [directo, .. estilos] : estilos;

        if (Marcado<Vanish>(run, estilos) || Marcado<SpecVanish>(run, estilos)) return MotivoOculto.MarcadoOculto;
        if (cadena.Any(f => f.ChildElements.Any(p => !EsFormatoConocido(p)))) return MotivoOculto.FormatoDudoso;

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

        if (letra is null || Fondos(cadena) is not { } fondos) return MotivoOculto.FormatoDudoso;
        return fondos.Any(f => Contraste(letra.Value, f) < ContrasteMinimo) ? MotivoOculto.ColorDelFondo : null;
    }

    // --- De dónde sale el formato ---

    /// <summary>
    /// El formato que un run hereda, de lo más cercano a lo más general: su estilo de carácter, el del párrafo, el de
    /// las tablas en las que está y los valores por defecto del documento.
    /// </summary>
    private IEnumerable<OpenXmlElement> FormatosDeEstilos(Run run)
    {
        foreach (var estilo in Estilos(run.RunProperties?.RunStyle?.Val?.Value, null))
            if (estilo.StyleRunProperties is { } formato) yield return formato;
        foreach (var estilo in EstilosDelParrafo())
            if (estilo.StyleRunProperties is { } formato) yield return formato;
        foreach (var estilo in _tablas.SelectMany(EstilosDeTabla))
            if (estilo.StyleRunProperties is { } formato) yield return formato;
        if (_formatoPorDefecto is not null) yield return _formatoPorDefecto;
    }

    private IEnumerable<Style> EstilosDelParrafo() =>
        Estilos(_parrafo.ParagraphProperties?.ParagraphStyleId?.Val?.Value, _estiloParrafoPorDefecto);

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

    private bool EsTablaDudosa(Table tabla)
    {
        if (_tablasDudosas.TryGetValue(tabla, out var dudosa)) return dudosa;
        dudosa = EstilosDeTabla(tabla)
            .SelectMany(e => e.Elements<TableStyleProperties>())
            .Any(c => c.Descendants().Any(d => d.NamespaceUri != W || !CondicionalInofensivo.Contains(d.LocalName)));
        return _tablasDudosas[tabla] = dudosa;
    }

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
    /// fila o la tabla (y su estilo) o, si no hay nada, los de la página. Null si hay un fondo y no se sabe cuál es.
    /// </summary>
    private List<Rgb>? Fondos(List<OpenXmlElement> cadena)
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
            yield return DeSombreado(_parrafo.ParagraphProperties?.GetFirstChild<Shading>());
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
