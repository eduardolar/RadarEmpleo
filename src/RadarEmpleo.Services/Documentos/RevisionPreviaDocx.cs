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

    private const string ArchivoTipos = "[Content_Types].xml";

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

        // La lista de tipos va primero: dice qué partes son XML, se llamen como se llamen.
        var listaTipos = zip.GetEntry(ArchivoTipos);
        var tipos = listaTipos is null ? new TiposDeclarados([], []) : LeerTipos(listaTipos);

        foreach (var entrada in zip.Entries.Where(e => e != listaTipos))
        {
            // OpenXml lee como XML la parte que digan las relaciones y la lista de tipos, no la que tenga un nombre
            // concreto: se revisa la que se llame como un XML, la que la lista declare XML y la que lo parezca.
            var tipo = tipos.De(entrada.FullName);
            var nombreXml = ExtensionesXml.Contains(Path.GetExtension(entrada.Name), StringComparer.OrdinalIgnoreCase);
            if (!nombreXml && !EsTipoXml(tipo) && !PareceXml(entrada)) continue;
            if (!nombreXml && tipo?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true) ComprobarImagen(entrada);
            else ComprobarXml(entrada);
        }
    }

    /// <summary>Los tipos de contenido de <c>[Content_Types].xml</c>: por extensión y, para partes concretas, por nombre.</summary>
    private sealed record TiposDeclarados(Dictionary<string, string> PorExtension, Dictionary<string, string> PorParte)
    {
        public string? De(string nombre) =>
            PorParte.TryGetValue("/" + nombre, out var tipo) ? tipo
            : PorExtension.TryGetValue(Path.GetExtension(nombre).TrimStart('.'), out tipo) ? tipo
            : null;
    }

    private static TiposDeclarados LeerTipos(ZipArchiveEntry entrada)
    {
        ComprobarXml(entrada);
        var tipos = new TiposDeclarados(new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase));
        using var flujo = entrada.Open();
        using var lector = XmlReader.Create(flujo, Opciones());
        while (lector.Read())
        {
            if (lector.NodeType != XmlNodeType.Element || lector.GetAttribute("ContentType") is not { } tipo) continue;
            if (lector.LocalName == "Default" && lector.GetAttribute("Extension") is { } extension) tipos.PorExtension.TryAdd(extension, tipo);
            else if (lector.LocalName == "Override" && lector.GetAttribute("PartName") is { } parte) tipos.PorParte.TryAdd(parte, tipo);
        }
        return tipos;
    }

    /// <summary>«application/xml», «text/xml» o cualquiera acabado en «+xml» (el del cuerpo, los estilos, un SVG…).</summary>
    private static bool EsTipoXml(string? tipo) =>
        tipo is not null && (tipo.EndsWith("+xml", StringComparison.OrdinalIgnoreCase) || tipo.EndsWith("/xml", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// ¿Empieza por «&lt;» (tras la marca de orden de bytes y todos los espacios que haya) o está en UTF-16? Si los
    /// espacios no se acaban antes del tope de una parte XML, se da por XML y la revisión la rechaza por tamaño.
    /// </summary>
    private static bool PareceXml(ZipArchiveEntry entrada)
    {
        using var flujo = entrada.Open();
        var bloque = new byte[4096];
        var leidos = flujo.ReadAtLeast(bloque, 3, throwOnEndOfStream: false);
        var bytes = bloque.AsSpan(0, leidos);
        if (bytes.StartsWith<byte>([0xFF, 0xFE]) || bytes.StartsWith<byte>([0xFE, 0xFF])) return true;
        if (bytes.StartsWith<byte>([0xEF, 0xBB, 0xBF])) bytes = bytes[3..];
        long vistos = 0;
        while (true)
        {
            foreach (var b in bytes)
            {
                if (b is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')) return b == (byte)'<';
            }
            vistos += bytes.Length;
            if (vistos > MaximoCaracteresPorParte) return true;
            leidos = flujo.Read(bloque);
            if (leidos == 0) return false;
            bytes = bloque.AsSpan(0, leidos);
        }
    }

    private static XmlReaderSettings Opciones(DtdProcessing dtd = DtdProcessing.Prohibit) => new()
    {
        DtdProcessing = dtd,
        XmlResolver = null,
        // Por si el zip miente sobre lo que ocupa la parte: de aquí no pasa.
        MaxCharactersInDocument = MaximoCaracteresPorParte,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true
    };

    /// <summary>
    /// Una imagen en XML (un SVG): ni OpenXml ni el lector la abren como XML, pero Inkscape e Illustrator le ponen un
    /// DTD, a veces con entidades. Se miran los mismos topes saltándose el DTD y, si después no se puede leer (una
    /// entidad que solo el DTD declaraba), se deja: cualquier lector se pararía en el mismo sitio, y lo que hay antes
    /// ya está revisado.
    /// </summary>
    private static void ComprobarImagen(ZipArchiveEntry entrada)
    {
        try
        {
            ComprobarXml(entrada, DtdProcessing.Ignore);
        }
        catch (XmlException)
        {
            // No es un XML que se pueda leer: como imagen, no es asunto del lector.
        }
    }

    private static void ComprobarXml(ZipArchiveEntry entrada, DtdProcessing dtd = DtdProcessing.Prohibit)
    {
        if (entrada.Length > MaximoCaracteresPorParte)
            throw new ValidacionException("El documento tiene demasiado texto para ser un CV.");
        using var flujo = entrada.Open();
        using var lector = XmlReader.Create(flujo, Opciones(dtd));
        while (lector.Read())
        {
            if (lector.Depth > MaximoProfundidad)
                throw new ValidacionException("El documento tiene demasiados niveles anidados (tablas dentro de tablas, por ejemplo).");
        }
    }
}
