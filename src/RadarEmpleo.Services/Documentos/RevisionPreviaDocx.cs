using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Documentos;

/// <summary>
/// Mira el .docx como lo que es, un zip con XML dentro, antes de dárselo a OpenXml: un archivo pequeño puede llevar
/// cientos de tablas metidas unas en otras (y tirar el proceso entero al recorrerlas), descomprimirse en gigas o
/// declarar un DTD. Aquí se rechaza con un mensaje para el usuario y sin cargar nada en memoria.
/// </summary>
internal static partial class RevisionPreviaDocx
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

        // Una parte partida en trozos («word/document.xml/[0].piece» … «[3].last.piece») se lee aquí trozo a trozo y
        // OpenXml la junta: la profundidad de cada trozo no dice nada de la del todo. Word nunca guarda así.
        if (zip.Entries.Any(e => Trozo().IsMatch(e.FullName)))
            throw new ValidacionException("El documento tiene partes partidas en trozos: guárdalo de nuevo en Word.");

        // La lista de tipos va primero: dice qué partes son XML, se llamen como se llamen. OpenXml la busca sin
        // distinguir mayúsculas, y aquí igual.
        var listaTipos = zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, ArchivoTipos, StringComparison.OrdinalIgnoreCase));
        var tipos = listaTipos is null ? new TiposDeclarados([], []) : LeerTipos(listaTipos);

        // Sin adivinar por el contenido: todas las partes pasan por el lector de profundidad. Las que por nombre o por
        // tipo declarado tienen que ser XML, con todo el rigor; las demás (imágenes, también un SVG) solo hasta donde
        // se puedan leer como XML.
        foreach (var entrada in zip.Entries.Where(e => e != listaTipos))
        {
            var tipo = tipos.De(entrada.FullName);
            var nombreXml = ExtensionesXml.Contains(Path.GetExtension(entrada.Name), StringComparer.OrdinalIgnoreCase);
            var esImagen = tipo?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true;
            if (nombreXml || (EsTipoXml(tipo) && !esImagen)) ComprobarXml(entrada);
            else ComprobarSiEsXml(entrada);
        }
    }

    [GeneratedRegex(@"/\[\d+\](\.last)?\.piece$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Trozo();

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
    /// Una parte que no tiene por qué ser XML (una foto, un SVG, un binario): se lee como XML saltándose el DTD (Inkscape
    /// e Illustrator lo ponen), con los mismos topes. En cuanto deja de poder leerse, se deja: cualquier lector XML se
    /// pararía en el mismo sitio, y lo que hay antes ya está revisado. Así da igual cómo empiece o en qué codificación
    /// venga: si OpenXml la puede leer como XML, aquí también se ha leído.
    /// </summary>
    private static void ComprobarSiEsXml(ZipArchiveEntry entrada)
    {
        try
        {
            ComprobarXml(entrada, estricto: false);
        }
        catch (XmlException)
        {
            // No es XML (o deja de serlo): no es asunto del lector.
        }
    }

    /// <param name="estricto">Sin DTD y con tope de tamaño según el zip; si no, el tope es el del lector.</param>
    private static void ComprobarXml(ZipArchiveEntry entrada, bool estricto = true)
    {
        if (estricto && entrada.Length > MaximoCaracteresPorParte)
            throw new ValidacionException("El documento tiene demasiado texto para ser un CV.");
        using var flujo = entrada.Open();
        using var lector = XmlReader.Create(flujo, Opciones(estricto ? DtdProcessing.Prohibit : DtdProcessing.Ignore));
        while (lector.Read())
        {
            if (lector.Depth > MaximoProfundidad)
                throw new ValidacionException("El documento tiene demasiados niveles anidados (tablas dentro de tablas, por ejemplo).");
        }
    }
}
