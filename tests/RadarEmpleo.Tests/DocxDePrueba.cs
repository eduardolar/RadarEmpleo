using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;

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
        "xmlns:v=\"urn:schemas-microsoft-com:vml\"";

    /// <summary>Un .docx con ese cuerpo (párrafos y tablas) y, si se dan, esos estilos y esas otras partes.</summary>
    public static MemoryStream Crear(string cuerpo, string? estilos = null, Action<MainDocumentPart>? partes = null,
        WordprocessingDocumentType tipo = WordprocessingDocumentType.Document)
    {
        var flujo = new MemoryStream();
        using (var documento = WordprocessingDocument.Create(flujo, tipo))
        {
            var principal = documento.AddMainDocumentPart();
            Escribir(principal, "document", $"<w:body>{cuerpo}<w:sectPr/></w:body>");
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
