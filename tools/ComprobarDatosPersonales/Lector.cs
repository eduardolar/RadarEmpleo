using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace RadarEmpleo.ComprobarDatosPersonales;

/// <summary>
/// Un trozo de texto sacado de un archivo. <see cref="Binario"/>: sin números de línea que sirvan. Con <see cref="Aviso"/>,
/// no hay texto: es un hallazgo (por ejemplo, que no se ha podido revisar entero). Con <see cref="Nombre"/>, el texto es
/// el nombre de una entrada de un zip.
/// </summary>
public sealed record TextoArchivo(string Origen, string Texto, bool Binario, string? Aviso = null, bool Nombre = false);

/// <summary>
/// Saca el texto que se puede buscar de unos bytes, según lo que son por dentro y no por su extensión: un zip (.docx,
/// .xlsx, .odt, .zip…), todas sus entradas menos las imágenes; un PDF, los metadatos, los flujos FlateDecode y el texto
/// de sus operadores; un binario (PNG, GIF, MP4, la .db…), sus cadenas en bruto, por bloques; y un texto, entero. Nunca
/// descomprime más de <see cref="TopeTotal"/> por archivo ni <see cref="TopeEntrada"/> por entrada o flujo.
/// </summary>
public static partial class Lector
{
    public const long TopeEntrada = 20L << 20, TopeTotal = 50L << 20;
    public const string AvisoIncompleto = "no se ha podido revisar entero";
    public const string AvisoPdf = "PDF: revisar a mano (texto que no se puede leer)";
    public const string AvisoLfs = "puntero LFS: revisar a mano el archivo real";
    private const int Bloque = 1 << 20, Solape = 512, ProfundidadMaxima = 2;
    private const string InicioLfs = "version https://git-lfs.github.com/spec/v1";
    private static readonly string[] Imagenes = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".emf", ".wmf", ".ico"];

    private static readonly UTF8Encoding Utf8 = new(false), Utf8Estricto = new(false, throwOnInvalidBytes: true);

    [GeneratedRegex(@"</(?:w:p|a:p|si|row|text:p|text:h)>|<w:br/>|<w:tab/>")]
    private static partial Regex FinParrafoXml();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex EtiquetaXml();

    // Lo que no es texto latino (de un binario o de UTF-16 mal alineado) parte las cadenas.
    [GeneratedRegex(@"[^\t\x20-\x7E\u00A0-\u024F]+")]
    private static partial Regex NoTexto();

    // Filtros de PDF que no se descomprimen aquí, y fuentes cuyo texto son índices de glifos.
    [GeneratedRegex(@"/(?:LZWDecode|ASCII85Decode|A85|ASCIIHexDecode|AHx|RunLengthDecode|Identity-H)\b")]
    private static partial Regex PdfIlegible();

    // Los trozos de texto de un flujo de contenido: cadenas, hexadecimales, números (el kerning de TJ) y operadores.
    [GeneratedRegex(@"\((?<literal>(?:\\[\s\S]|[^\\()]|\((?:\\[\s\S]|[^\\()])*\))*)\)|<(?!<)(?<hex>[0-9A-Fa-f\s]*)>|(?<numero>-?[0-9]*\.?[0-9]+)|(?<op>\[|\]|\bT[Jj*dD](?![A-Za-z])|\bET\b|'|"")")]
    private static partial Regex TrozoPdf();

    /// <summary>Lee un archivo sin bloquearlo a los demás (aunque otro lo esté escribiendo o borrando).</summary>
    public static List<TextoArchivo> Leer(string ruta, string relativa)
    {
        using var flujo = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (flujo.Length > TopeTotal)
        {
            // Demasiado grande para abrirlo: solo sus cadenas en bruto, bloque a bloque.
            var inicio = new byte[1024];
            flujo.ReadAtLeast(inicio, inicio.Length, throwOnEndOfStream: false);
            flujo.Position = 0;
            List<TextoArchivo> cadenas = [.. Cadenas(flujo).Select(t => new TextoArchivo(relativa, t, true))];
            if (EsZip(inicio) || EsPdf(inicio)) cadenas.Add(new(relativa, "", true, AvisoIncompleto));
            return cadenas;
        }
        var bytes = new byte[flujo.Length];
        flujo.ReadExactly(bytes);
        return Contenido(relativa, bytes);
    }

    /// <summary>El texto de unos bytes según lo que son por dentro, sin descomprimir más de <paramref name="tope"/>.</summary>
    public static List<TextoArchivo> Contenido(string origen, byte[] bytes, long tope = TopeTotal) =>
        Contenido(origen, bytes, new Presupuesto { Restante = tope }, 0);

    /// <summary>
    /// Si el texto de unos bytes ya lo da el diff de git (texto UTF-8 sin NUL, que no es zip, PDF ni puntero LFS): en el
    /// historial, esos blobs no hace falta leerlos otra vez.
    /// </summary>
    public static bool LoDaElDiff(byte[] bytes)
    {
        if (EsZip(bytes) || EsPdf(bytes) || bytes.AsSpan(0, Math.Min(bytes.Length, 8000)).Contains((byte)0)) return false;
        try
        {
            return !Utf8Estricto.GetString(bytes).StartsWith(InicioLfs, StringComparison.Ordinal);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private sealed class Presupuesto
    {
        public long Restante { get; set; }
    }

    private static List<TextoArchivo> Contenido(string origen, byte[] bytes, Presupuesto presupuesto, int profundidad)
    {
        if (EsZip(bytes))
            return profundidad < ProfundidadMaxima ? Zip(origen, bytes, presupuesto, profundidad)
                // Un zip más hondo no se abre: sus cadenas en bruto y un aviso de que no se ha revisado entero.
                : [.. Binario(origen, bytes), new(origen, "", true, AvisoIncompleto)];
        if (EsPdf(bytes)) return Pdf(origen, bytes, presupuesto);
        if (bytes.AsSpan(0, Math.Min(bytes.Length, 8000)).Contains((byte)0)) return Binario(origen, bytes);
        return Texto(origen, bytes);
    }

    private static bool EsZip(ReadOnlySpan<byte> bytes) => bytes.StartsWith("PK\u0003\u0004"u8);

    private static bool EsPdf(ReadOnlySpan<byte> bytes) => bytes[..Math.Min(bytes.Length, 1024)].IndexOf("%PDF-"u8) >= 0;

    private static List<TextoArchivo> Binario(string origen, byte[] bytes) =>
        [.. Cadenas(new MemoryStream(bytes)).Select(t => new TextoArchivo(origen, t, true))];

    // UTF-8; si no lo es del todo (un archivo en Latin-1 o Windows-1252), se mira también leído como Latin-1. Un puntero
    // de Git LFS es un aviso: el archivo de verdad no está aquí.
    private static List<TextoArchivo> Texto(string origen, byte[] bytes)
    {
        List<TextoArchivo> textos;
        try
        {
            textos = [new(origen, Utf8Estricto.GetString(bytes).TrimStart('\uFEFF'), false)];
        }
        catch (DecoderFallbackException)
        {
            textos = [new(origen, Utf8.GetString(bytes), false), new(origen, Encoding.Latin1.GetString(bytes), false)];
        }
        if (textos[0].Texto.StartsWith(InicioLfs, StringComparison.Ordinal)) textos.Add(new(origen, "", true, AvisoLfs));
        return textos;
    }

    /// <summary>
    /// Todas las entradas del zip menos las imágenes, cada una según lo que es (un zip dentro de otro, una vez más). El XML,
    /// también sin etiquetas: Word parte las palabras en varios trozos. El nombre de cada entrada (también de las imágenes)
    /// se busca aparte. Una entrada que no se puede abrir (LZMA, cifrada…) es un aviso, y se sigue con las demás.
    /// </summary>
    private static List<TextoArchivo> Zip(string origen, byte[] bytes, Presupuesto presupuesto, int profundidad)
    {
        var textos = new List<TextoArchivo>();
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes));
            foreach (var entrada in zip.Entries)
            {
                var nombre = $"{origen}!{entrada.FullName}";
                textos.Add(new(nombre, entrada.FullName, true, Nombre: true));
                if (entrada.FullName.EndsWith('/') || Imagenes.Contains(Path.GetExtension(entrada.FullName).ToLowerInvariant())) continue;
                byte[]? contenido;
                try
                {
                    contenido = LeerConTope(entrada.Open(), Math.Min(TopeEntrada, presupuesto.Restante));
                }
                catch (Exception e) when (e is InvalidDataException or NotSupportedException or IOException)
                {
                    textos.Add(new(nombre, "", true, AvisoIncompleto));
                    continue;
                }
                if (contenido is null)
                {
                    textos.Add(new(nombre, "", true, AvisoIncompleto));
                    break;
                }
                presupuesto.Restante -= contenido.Length;
                foreach (var t in Contenido(nombre, contenido, presupuesto, profundidad + 1))
                {
                    textos.Add(t with { Binario = true });
                    if (!t.Binario && t.Aviso is null)
                        textos.Add(new(nombre, WebUtility.HtmlDecode(EtiquetaXml().Replace(FinParrafoXml().Replace(t.Texto, "\n"), "")), true));
                }
            }
        }
        catch (InvalidDataException)
        {
            textos.AddRange(Binario(origen, bytes));
        }
        return textos;
    }

    /// <summary>
    /// El PDF en bruto (metadatos y texto sin comprimir), cada flujo FlateDecode descomprimido y el texto de sus operadores
    /// (Tj, TJ, cadenas hexadecimales y octales). Si tiene texto que no se puede leer, un aviso para revisarlo a mano.
    /// </summary>
    private static List<TextoArchivo> Pdf(string origen, byte[] bytes, Presupuesto presupuesto)
    {
        var textos = Binario(origen, bytes);
        var latin = Encoding.Latin1.GetString(bytes);
        var legible = new StringBuilder();
        for (var i = latin.IndexOf("stream", StringComparison.Ordinal); i >= 0; i = latin.IndexOf("stream", i + 6, StringComparison.Ordinal))
        {
            // «stream» seguido de un salto de línea y sin «end» delante: empieza un flujo.
            var resto = latin.AsSpan(i + 6);
            var inicio = resto.StartsWith("\r\n") ? i + 8 : resto.StartsWith("\n") ? i + 7 : -1;
            if (inicio < 0 || i >= 3 && latin.AsSpan(i - 3, 3).SequenceEqual("end")) continue;
            // El diccionario es todo lo que hay desde «obj» (no el último «<<», que puede ser el de /DecodeParms).
            var objeto = latin.LastIndexOf("obj", i, StringComparison.Ordinal);
            if (objeto < 0 || objeto >= 3 && latin.AsSpan(objeto - 3, 3).SequenceEqual("end")) continue;
            var fin = latin.IndexOf("endstream", inicio, StringComparison.Ordinal);
            if (fin < 0 || latin.IndexOf("/FlateDecode", objeto, i - objeto, StringComparison.Ordinal) < 0) continue;
            try
            {
                var zlib = new ZLibStream(new MemoryStream(bytes, inicio, fin - inicio), CompressionMode.Decompress);
                if (LeerConTope(zlib, Math.Min(TopeEntrada, presupuesto.Restante)) is not { } contenido)
                {
                    textos.Add(new(origen, "", true, AvisoIncompleto));
                    break;
                }
                presupuesto.Restante -= contenido.Length;
                textos.AddRange(Binario(origen, contenido));
                legible.Append(TextoPdf(Encoding.Latin1.GetString(contenido)));
            }
            catch (InvalidDataException)
            {
                // Un flujo roto no para la búsqueda: el resto del PDF se sigue mirando.
            }
        }
        if (legible.Length > 0) textos.Add(new(origen, legible.ToString(), true));
        if (PdfIlegible().IsMatch(latin) || legible.Length == 0 && latin.Contains("/Font")) textos.Add(new(origen, "", true, AvisoPdf));
        return textos;
    }

    /// <summary>
    /// El texto de un flujo de contenido: las cadenas de Tj, ', " y TJ unidas (en TJ, un hueco grande es un espacio), un
    /// espacio entre operadores y un salto en cada ET.
    /// </summary>
    public static string TextoPdf(string contenido)
    {
        var sb = new StringBuilder();
        var enArray = false;
        foreach (Match m in TrozoPdf().Matches(contenido))
        {
            if (m.Groups["literal"].Success) sb.Append(Cadena(Literal(m.Groups["literal"].Value)));
            else if (m.Groups["hex"].Success) sb.Append(Cadena(Hex(m.Groups["hex"].Value)));
            else if (m.Groups["numero"].Success)
            {
                if (enArray && double.TryParse(m.Value, System.Globalization.CultureInfo.InvariantCulture, out var hueco) && hueco < -200) sb.Append(' ');
            }
            else if (m.Value == "[") enArray = true;
            else if (m.Value == "]") enArray = false;
            else sb.Append(m.Value == "ET" ? '\n' : ' ');
        }
        return sb.ToString();
    }

    // Una cadena literal de PDF: escapes de una letra, octales de hasta tres cifras y líneas partidas con «\».
    private static string Literal(string texto)
    {
        var sb = new StringBuilder(texto.Length);
        for (var i = 0; i < texto.Length; i++)
        {
            if (texto[i] != '\\' || i + 1 >= texto.Length) { sb.Append(texto[i]); continue; }
            var c = texto[++i];
            if (c is >= '0' and <= '7')
            {
                var octal = 0;
                for (var n = 0; n < 3 && i < texto.Length && texto[i] is >= '0' and <= '7'; n++, i++) octal = octal * 8 + texto[i] - '0';
                sb.Append((char)(octal & 0xFF));
                i--;
            }
            else if (c == '\r') { if (i + 1 < texto.Length && texto[i + 1] == '\n') i++; }
            else if (c != '\n') sb.Append(c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'b' => '\b', 'f' => '\f', _ => c });
        }
        return sb.ToString();
    }

    private static string Hex(string hex)
    {
        var cifras = string.Concat(hex.Where(char.IsAsciiHexDigit));
        if (cifras.Length % 2 == 1) cifras += "0";
        return Encoding.Latin1.GetString(Convert.FromHexString(cifras));
    }

    // Las cadenas con BOM FE FF van en UTF-16BE; las demás, byte a byte.
    private static string Cadena(string bytes) =>
        bytes.StartsWith("þÿ") ? Encoding.BigEndianUnicode.GetString(Encoding.Latin1.GetBytes(bytes[2..])) : bytes;

    /// <summary>Todo el flujo si no pasa del tope (y lo cierra); si pasa, null: así una bomba no llena la memoria.</summary>
    public static byte[]? LeerConTope(Stream flujo, long tope)
    {
        using (flujo)
        {
            var salida = new MemoryStream();
            var buffer = new byte[81920];
            int leidos;
            while ((leidos = flujo.Read(buffer)) > 0)
            {
                if (salida.Length + leidos > tope) return null;
                salida.Write(buffer, 0, leidos);
            }
            return salida.ToArray();
        }
    }

    /// <summary>
    /// Las cadenas de un binario, por bloques de 1 MB que se solapan un poco (para no partir un dato): cada bloque leído
    /// como UTF-8, Latin-1 y UTF-16 (LE y BE, en las dos alineaciones).
    /// </summary>
    public static IEnumerable<string> Cadenas(Stream flujo)
    {
        var buffer = new byte[Bloque + Solape];
        var guardados = 0;
        while (true)
        {
            var leidos = flujo.ReadAtLeast(buffer.AsMemory(guardados).Span, buffer.Length - guardados, throwOnEndOfStream: false);
            if (leidos == 0) yield break;
            var largo = guardados + leidos;
            yield return Decodificar(buffer, largo);
            if (largo < buffer.Length) yield break;
            Array.Copy(buffer, largo - Solape, buffer, 0, Solape);
            guardados = Solape;
        }
    }

    private static string Decodificar(byte[] bytes, int largo)
    {
        var impar = Math.Max(largo - 1, 0);
        string[] lecturas =
        [
            Encoding.UTF8.GetString(bytes, 0, largo), Encoding.Latin1.GetString(bytes, 0, largo),
            Encoding.Unicode.GetString(bytes, 0, largo), Encoding.Unicode.GetString(bytes, Math.Min(1, largo), impar),
            Encoding.BigEndianUnicode.GetString(bytes, 0, largo), Encoding.BigEndianUnicode.GetString(bytes, Math.Min(1, largo), impar)
        ];
        return string.Join('\n', lecturas.Select(l => NoTexto().Replace(l, "\n")));
    }
}
