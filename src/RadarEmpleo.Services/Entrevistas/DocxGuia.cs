using System.Globalization;
using System.Text;
using System.Xml;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace RadarEmpleo.Services.Entrevistas;

/// <summary>
/// Pasa a un .docx sencillo, hecho desde cero con OpenXml (sin plantilla), el Markdown de <see cref="GuiaMarkdown"/>: los
/// títulos, los párrafos, las viñetas y el checklist, con sus negritas y cursivas. Solo entiende lo que escribe
/// <see cref="GuiaMarkdown"/>: lo escapado (<c>\*</c>) y el código (<c>`…`</c>) salen como texto. Pura salvo el flujo.
/// </summary>
public static class DocxGuia
{
    /// <summary>Cómo sale una línea según cómo empieza. El tamaño va en medios puntos.</summary>
    private sealed record Bloque(string Prefijo, int Tamano, bool Negrita, bool Cursiva, string? Vineta, int EspacioAntes);

    private const int TamanoNormal = 22;

    // En orden: «- [ ] » antes que «- ».
    private static readonly Bloque[] Bloques =
    [
        new("# ", 32, true, false, null, 0),
        new("## ", 28, true, false, null, 240),
        new("### ", 24, true, false, null, 120),
        new("- [ ] ", TamanoNormal, false, false, "☐", 0),
        new("- ", TamanoNormal, false, false, "•", 0),
        new("> ", TamanoNormal, false, true, null, 0),
    ];

    private static readonly Bloque Normal = new("", TamanoNormal, false, false, null, 0);

    /// <summary>Escribe en <paramref name="destino"/> (que se tiene que poder leer, escribir y mover) el .docx de <paramref name="markdown"/>.</summary>
    public static void Escribir(string markdown, Stream destino)
    {
        using var documento = WordprocessingDocument.Create(destino, WordprocessingDocumentType.Document);
        var principal = documento.AddMainDocumentPart();
        principal.AddNewPart<StyleDefinitionsPart>().Styles = Estilos();
        var cuerpo = new Body();
        foreach (var linea in markdown.Split('\n'))
            if (linea.Length > 0) cuerpo.Append(Parrafo(linea));
        // A4 con márgenes de 2 cm.
        cuerpo.Append(new SectionProperties(
            new PageSize { Width = 11906, Height = 16838 },
            new PageMargin { Top = 1134, Bottom = 1134, Left = 1134, Right = 1134, Header = 708, Footer = 708, Gutter = 0 }));
        principal.Document = new Document(cuerpo);
    }

    /// <summary>Calibri de 11 puntos, en español y con un poco de aire entre párrafos.</summary>
    private static Styles Estilos() => new(new DocDefaults(
        new RunPropertiesDefault(new RunPropertiesBaseStyle(
            new RunFonts { Ascii = "Calibri", HighAnsi = "Calibri", ComplexScript = "Calibri", EastAsia = "Calibri" },
            new FontSize { Val = TamanoNormal.ToString(CultureInfo.InvariantCulture) },
            new Languages { Val = "es-ES" })),
        new ParagraphPropertiesDefault(new ParagraphPropertiesBaseStyle(
            new SpacingBetweenLines { After = "120", Line = "264", LineRule = LineSpacingRuleValues.Auto }))));

    private static Paragraph Parrafo(string linea)
    {
        var bloque = Bloques.FirstOrDefault(b => linea.StartsWith(b.Prefijo, StringComparison.Ordinal)) ?? Normal;
        var propiedades = new ParagraphProperties();
        if (bloque.Negrita) propiedades.Append(new KeepNext());
        if (bloque.EspacioAntes > 0) propiedades.Append(new SpacingBetweenLines { Before = bloque.EspacioAntes.ToString(CultureInfo.InvariantCulture) });
        if (bloque.Vineta is not null) propiedades.Append(new Indentation { Left = "360", Hanging = "360" });

        var parrafo = new Paragraph(propiedades);
        if (bloque.Vineta is { } vineta) parrafo.Append(new Run(new Text(vineta), new TabChar()));
        foreach (var (texto, negrita, cursiva) in Trozos(linea[bloque.Prefijo.Length..]))
        {
            var formato = new RunProperties();
            if (negrita || bloque.Negrita) formato.Append(new Bold());
            if (cursiva || bloque.Cursiva) formato.Append(new Italic());
            if (bloque.Tamano != TamanoNormal) formato.Append(new FontSize { Val = bloque.Tamano.ToString(CultureInfo.InvariantCulture) });
            parrafo.Append(new Run(formato, new Text(texto) { Space = SpaceProcessingModeValues.Preserve }));
        }
        return parrafo;
    }

    /// <summary>
    /// Una línea de <see cref="GuiaMarkdown"/> en trozos de texto con su formato: «**» cambia la negrita y «*» la cursiva;
    /// «\x» es la letra x tal cual; lo que va entre acentos graves, tal cual y sin el espacio de relleno.
    /// </summary>
    private static List<(string Texto, bool Negrita, bool Cursiva)> Trozos(string md)
    {
        var trozos = new List<(string, bool, bool)>();
        var actual = new StringBuilder();
        bool negrita = false, cursiva = false;
        void Cerrar()
        {
            var texto = SoloXml(actual.ToString());
            if (texto.Length > 0) trozos.Add((texto, negrita, cursiva));
            actual.Clear();
        }

        for (var i = 0; i < md.Length; i++)
        {
            var c = md[i];
            if (c == '\\' && i + 1 < md.Length)
            {
                actual.Append(md[++i]);
            }
            else if (c == '`')
            {
                var n = 1;
                while (i + n < md.Length && md[i + n] == '`') n++;
                // La valla de GuiaMarkdown es más larga que cualquier racha de dentro: la primera igual la cierra.
                var fin = md.IndexOf(new string('`', n), i + n, StringComparison.Ordinal);
                if (fin < 0)
                {
                    actual.Append(md, i, n);
                    i += n - 1;
                    continue;
                }
                var codigo = md[(i + n)..fin];
                if (codigo.Length >= 2 && codigo[0] == ' ' && codigo[^1] == ' ') codigo = codigo[1..^1];
                actual.Append(codigo);
                i = fin + n - 1;
            }
            else if (c == '*')
            {
                Cerrar();
                if (i + 1 < md.Length && md[i + 1] == '*')
                {
                    negrita = !negrita;
                    i++;
                }
                else cursiva = !cursiva;
            }
            else actual.Append(c);
        }
        Cerrar();
        return trozos;
    }

    /// <summary>
    /// <paramref name="texto"/> sin lo que no puede ir en un XML 1.0 (U+FFFE, U+FFFF, caracteres de control, suplentes
    /// sueltos): OpenXml no guardaría el documento.
    /// </summary>
    private static string SoloXml(string texto)
    {
        var limpio = new StringBuilder(texto.Length);
        for (var i = 0; i < texto.Length; i++)
        {
            if (XmlConvert.IsXmlChar(texto[i])) limpio.Append(texto[i]);
            else if (i + 1 < texto.Length && XmlConvert.IsXmlSurrogatePair(texto[i + 1], texto[i])) limpio.Append(texto, i++, 2);
        }
        return limpio.ToString();
    }
}
