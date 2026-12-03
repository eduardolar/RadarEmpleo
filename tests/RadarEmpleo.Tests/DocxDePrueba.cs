using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace RadarEmpleo.Tests;

/// <summary>
/// Crea en memoria los .docx de los tests a partir del XML de su cuerpo: todos son inventados y ninguno sale de la
/// carpeta Curriculum. El XML va tal cual al archivo, para probar justo lo que Word escribiría.
/// </summary>
internal static class DocxDePrueba
{
    private const string Espacios =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" " +
        "xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" " +
        "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" " +
        "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" " +
        "xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\" " +
        "xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\" " +
        "xmlns:v=\"urn:schemas-microsoft-com:vml\"";

    /// <summary>Un .docx con ese cuerpo (párrafos y tablas) y, si se dan, esos estilos y esas otras partes.</summary>
    public static MemoryStream Crear(string cuerpo, string? estilos = null, Action<MainDocumentPart>? partes = null,
        WordprocessingDocumentType tipo = WordprocessingDocumentType.Document, string antesDelCuerpo = "")
    {
        var flujo = new MemoryStream();
        using (var documento = WordprocessingDocument.Create(flujo, tipo))
        {
            var principal = documento.AddMainDocumentPart();
            Escribir(principal, "document", $"{antesDelCuerpo}<w:body>{cuerpo}<w:sectPr/></w:body>");
            if (estilos is not null) Escribir(principal.AddNewPart<StyleDefinitionsPart>(), "styles", estilos);
            partes?.Invoke(principal);
        }
        flujo.Position = 0;
        return flujo;
    }

    /// <summary>Escribe una parte: <paramref name="raiz"/> es el nombre de su elemento raíz («hdr», «comments»…).</summary>
    public static void Escribir(OpenXmlPart parte, string raiz, string contenido)
    {
        using var xml = new MemoryStream(Encoding.UTF8.GetBytes($"<w:{raiz} {Espacios}>{contenido}</w:{raiz}>"));
        parte.FeedData(xml);
    }

    /// <summary>
    /// Un tema con el negro, el blanco, un azul oscuro (<c>dark2</c>) y un azul (<c>accent1</c>); los demás colores no
    /// existen, para probar qué pasa cuando el documento pide uno que el tema no tiene.
    /// </summary>
    public static void PonerTema(MainDocumentPart principal)
    {
        const string tema =
            "<a:theme xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" name=\"Prueba\"><a:themeElements>" +
            "<a:clrScheme name=\"Prueba\"><a:dk1><a:sysClr val=\"windowText\" lastClr=\"000000\"/></a:dk1>" +
            "<a:lt1><a:sysClr val=\"window\" lastClr=\"FFFFFF\"/></a:lt1><a:dk2><a:srgbClr val=\"1F3864\"/></a:dk2>" +
            "<a:accent1><a:srgbClr val=\"4472C4\"/></a:accent1></a:clrScheme></a:themeElements></a:theme>";
        using var xml = new MemoryStream(Encoding.UTF8.GetBytes(tema));
        principal.AddNewPart<ThemePart>().FeedData(xml);
    }

    /// <summary>Cambia (o añade) un archivo de dentro del .docx, sin pasar por OpenXml: para los archivos trampa.</summary>
    public static MemoryStream ConArchivo(MemoryStream docx, string nombre, byte[] contenido, CompressionLevel compresion = CompressionLevel.Optimal)
    {
        var copia = new MemoryStream();
        copia.Write(docx.ToArray());
        using (var zip = new ZipArchive(copia, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry(nombre)?.Delete();
            using var entrada = zip.CreateEntry(nombre, compresion).Open();
            entrada.Write(contenido);
        }
        copia.Position = 0;
        return copia;
    }

    /// <summary>Lo que hay en cada archivo de dentro del .docx.</summary>
    public static Dictionary<string, byte[]> Archivos(Stream docx)
    {
        docx.Position = 0;
        using var zip = new ZipArchive(docx, ZipArchiveMode.Read, leaveOpen: true);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var flujo = e.Open();
            using var memoria = new MemoryStream();
            flujo.CopyTo(memoria);
            return memoria.ToArray();
        });
    }

    /// <summary>Los fallos de esquema que encuentra el validador de OpenXml: un documento sano no da ninguno.</summary>
    public static List<string> FallosDeEsquema(Stream docx)
    {
        docx.Position = 0;
        using var documento = WordprocessingDocument.Open(docx, false);
        return [.. new OpenXmlValidator().Validate(documento).Select(f => $"{f.Path?.XPath}: {f.Description}")];
    }

    public static string P(params string[] contenido) => $"<w:p>{string.Concat(contenido)}</w:p>";

    /// <summary>Un run con ese texto y, si se da, ese formato (el interior de <c>w:rPr</c>).</summary>
    public static string R(string texto, string formato = "") =>
        $"<w:r>{(formato.Length == 0 ? "" : $"<w:rPr>{formato}</w:rPr>")}<w:t xml:space=\"preserve\">{texto}</w:t></w:r>";

    /// <summary>Una celda con esos párrafos y, si se da, ese color de fondo.</summary>
    public static string Celda(string parrafos, string? fondo = null) =>
        $"<w:tc>{(fondo is null ? "" : $"<w:tcPr><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{fondo}\"/></w:tcPr>")}{parrafos}</w:tc>";

    public static string Tabla(params string[] filas) => $"<w:tbl>{string.Concat(filas.Select(f => $"<w:tr>{f}</w:tr>"))}</w:tbl>";

    /// <summary>El XML del cuerpo tal como está guardado en el .docx.</summary>
    public static string Cuerpo(Stream docx)
    {
        docx.Position = 0;
        using var documento = WordprocessingDocument.Open(docx, false);
        return documento.MainDocumentPart!.Document!.Body!.OuterXml;
    }
}
