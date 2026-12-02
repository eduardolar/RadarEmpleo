using System.IO.Compression;
using System.Xml;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Documentos;

/// <summary>
/// Mira el .docx como lo que es, un zip con XML dentro, antes de dárselo a OpenXml: un archivo pequeño puede llevar
/// cientos de tablas metidas unas en otras (y tirar el proceso entero al recorrerlas), descomprimirse en gigas o
/// declarar un DTD. Aquí se rechaza con un mensaje para el usuario y sin cargar nada en memoria.
/// </summary>
internal static class RevisionPreviaDocx
{
    /// <summary>Un CV pesa unos cientos de KB, con foto incluida.</summary>
    public const long MaximoBytes = 5 * 1024 * 1024;

    public const int MaximoPartes = 200;

    /// <summary>Suma de lo que el zip dice que ocupa cada parte ya descomprimida.</summary>
    public const long MaximoBytesDescomprimidos = 50 * 1024 * 1024;

    /// <summary>Tope de cada parte XML, en bytes según el zip y en caracteres al leerla. También se le pasa a OpenXml.</summary>
    public const long MaximoCaracteresPorParte = 500_000;

    /// <summary>Niveles de XML anidados. Un documento de Word normal no pasa de 30.</summary>
    public const int MaximoProfundidad = 100;

    private static readonly string[] ExtensionesXml = [".xml", ".rels", ".vml"];

    /// <summary>Deja el flujo como esté; quien lo use después tiene que volver al principio.</summary>
    /// <exception cref="ValidacionException">El archivo pasa de algún tope.</exception>
    /// <exception cref="InvalidDataException">No es un zip.</exception>
    /// <exception cref="XmlException">Alguna parte no es XML bien formado, o declara un DTD.</exception>
    public static void Comprobar(Stream docx)
    {
        if (docx.Length > MaximoBytes)
            throw new ValidacionException("El documento pesa más de 5 MB: es demasiado grande para un CV.");

        docx.Position = 0;
        using var zip = new ZipArchive(docx, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count > MaximoPartes || zip.Entries.Sum(e => e.Length) > MaximoBytesDescomprimidos)
            throw new ValidacionException("El documento tiene demasiadas partes o es demasiado grande al descomprimirlo.");

        foreach (var entrada in zip.Entries)
        {
            // Lo que cuenta es el contenido, no el nombre: OpenXml lee como XML la parte que digan las relaciones.
            if (!ExtensionesXml.Contains(Path.GetExtension(entrada.Name), StringComparer.OrdinalIgnoreCase) && !PareceXml(entrada)) continue;
            if (entrada.Length > MaximoCaracteresPorParte)
                throw new ValidacionException("El documento tiene demasiado texto para ser un CV.");
            ComprobarXml(entrada);
        }
    }

    /// <summary>¿Empieza por «&lt;» (tras la marca de orden de bytes y los espacios) o está en UTF-16?</summary>
    private static bool PareceXml(ZipArchiveEntry entrada)
    {
        using var flujo = entrada.Open();
        var principio = new byte[64];
        var leidos = flujo.ReadAtLeast(principio, principio.Length, throwOnEndOfStream: false);
        var bytes = principio.AsSpan(0, leidos);
        if (bytes.StartsWith<byte>([0xFF, 0xFE]) || bytes.StartsWith<byte>([0xFE, 0xFF])) return true;
        if (bytes.StartsWith<byte>([0xEF, 0xBB, 0xBF])) bytes = bytes[3..];
        foreach (var b in bytes)
        {
            if (b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') continue;
            return b == (byte)'<';
        }
        return false;
    }

    private static void ComprobarXml(ZipArchiveEntry entrada)
    {
        var opciones = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            // Por si el zip miente sobre lo que ocupa la parte: de aquí no pasa.
            MaxCharactersInDocument = MaximoCaracteresPorParte,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true
        };
        using var flujo = entrada.Open();
        using var lector = XmlReader.Create(flujo, opciones);
        while (lector.Read())
        {
            if (lector.Depth > MaximoProfundidad)
                throw new ValidacionException("El documento tiene demasiados niveles anidados (tablas dentro de tablas, por ejemplo).");
        }
    }
}
