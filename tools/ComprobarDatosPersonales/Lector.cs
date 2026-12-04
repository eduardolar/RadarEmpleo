using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace RadarEmpleo.ComprobarDatosPersonales;

/// <summary>
/// Un trozo de texto sacado de un archivo. <see cref="Binario"/>: sin números de línea que sirvan. Con <see cref="Aviso"/>,
/// no hay texto: es un hallazgo (por ejemplo, que no se ha podido revisar entero).
/// </summary>
public sealed record TextoArchivo(string Origen, string Texto, bool Binario, string? Aviso = null);

/// <summary>
/// Saca el texto que se puede buscar de cada archivo: los de texto, enteros; .docx/.xlsx/.pptx, su XML; .pdf, los
/// metadatos y los flujos FlateDecode; el resto de binarios (PNG, GIF, MP4, la .db de SQLite…), sus cadenas en bruto, por
/// bloques. Nunca descomprime más de <see cref="TopeTotal"/> por archivo ni <see cref="TopeEntrada"/> por entrada o flujo.
/// </summary>
public static partial class Lector
{
    public const long TopeEntrada = 20L << 20, TopeTotal = 50L << 20;
    public const string AvisoIncompleto = "no se ha podido revisar entero";
    private const int Bloque = 1 << 20, Solape = 512;

    private static readonly UTF8Encoding Utf8 = new(false), Utf8Estricto = new(false, throwOnInvalidBytes: true);

    [GeneratedRegex(@"</(?:w:p|a:p|si|row)>|<w:br/>|<w:tab/>")]
    private static partial Regex FinParrafoXml();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex EtiquetaXml();

    // Lo que no es texto latino (de un binario o de UTF-16 mal alineado) parte las cadenas.
    [GeneratedRegex(@"[^\t\x20-\x7E\u00A0-\u024F]+")]
    private static partial Regex NoTexto();

    /// <summary>Lee un archivo sin bloquearlo a los demás (aunque otro lo esté escribiendo o borrando).</summary>
    public static List<TextoArchivo> Leer(string ruta, string relativa)
    {
        using var flujo = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var extension = Path.GetExtension(ruta).ToLowerInvariant();
        var compuesto = extension is ".docx" or ".xlsx" or ".pptx" or ".pdf";
        if (flujo.Length > TopeTotal)
        {
            // Demasiado grande para abrirlo: solo sus cadenas en bruto, bloque a bloque.
            List<TextoArchivo> cadenas = [.. Cadenas(flujo).Select(t => new TextoArchivo(relativa, t, true))];
            if (compuesto) cadenas.Add(new(relativa, "", true, AvisoIncompleto));
            return cadenas;
        }
        var bytes = new byte[flujo.Length];
        flujo.ReadExactly(bytes);
        return extension switch
        {
            ".docx" or ".xlsx" or ".pptx" => Office(relativa, bytes),
            ".pdf" => Pdf(relativa, bytes),
            _ when bytes.AsSpan(0, Math.Min(bytes.Length, 8000)).Contains((byte)0) => [.. Cadenas(new MemoryStream(bytes)).Select(t => new TextoArchivo(relativa, t, true))],
            _ => Texto(relativa, bytes)
        };
    }

    // UTF-8; si no lo es del todo (un archivo en Latin-1 o Windows-1252), se mira también leído como Latin-1.
    private static List<TextoArchivo> Texto(string relativa, byte[] bytes)
    {
        try
        {
            return [new(relativa, Utf8Estricto.GetString(bytes).TrimStart('﻿'), false)];
        }
        catch (DecoderFallbackException)
        {
            return [new(relativa, Utf8.GetString(bytes), false), new(relativa, Encoding.Latin1.GetString(bytes), false)];
        }
    }

    /// <summary>
    /// El XML de dentro del zip, dos veces: tal cual (atributos, como los enlaces de los .rels) y sin etiquetas (Word
    /// parte las palabras en varios trozos).
    /// </summary>
    public static List<TextoArchivo> Office(string relativa, byte[] bytes, long tope = TopeTotal)
    {
        var textos = new List<TextoArchivo>();
        long total = 0;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes));
            foreach (var entrada in zip.Entries.Where(e => e.FullName.EndsWith(".xml") || e.FullName.EndsWith(".rels")))
            {
                var origen = $"{relativa}!{entrada.FullName}";
                if (LeerConTope(entrada.Open(), Math.Min(TopeEntrada, tope - total)) is not { } contenido)
                {
                    textos.Add(new(origen, "", true, AvisoIncompleto));
                    break;
                }
                total += contenido.Length;
                var xml = Utf8.GetString(contenido);
                textos.Add(new(origen, xml, true));
                textos.Add(new(origen, WebUtility.HtmlDecode(EtiquetaXml().Replace(FinParrafoXml().Replace(xml, "\n"), "")), true));
            }
        }
        catch (InvalidDataException)
        {
            textos.AddRange(Cadenas(new MemoryStream(bytes)).Select(t => new TextoArchivo(relativa, t, true)));
        }
        return textos;
    }

    /// <summary>El PDF en bruto (metadatos y texto sin comprimir) y cada flujo FlateDecode descomprimido.</summary>
    public static List<TextoArchivo> Pdf(string relativa, byte[] bytes, long tope = TopeTotal)
    {
        List<TextoArchivo> textos = [.. Cadenas(new MemoryStream(bytes)).Select(t => new TextoArchivo(relativa, t, true))];
        var latin = Encoding.Latin1.GetString(bytes);
        long total = 0;
        for (var i = latin.IndexOf("stream", StringComparison.Ordinal); i >= 0; i = latin.IndexOf("stream", i + 6, StringComparison.Ordinal))
        {
            // «stream» seguido de un salto de línea y sin «end» delante: empieza un flujo.
            var resto = latin.AsSpan(i + 6);
            var inicio = resto.StartsWith("\r\n") ? i + 8 : resto.StartsWith("\n") ? i + 7 : -1;
            if (inicio < 0 || i >= 3 && latin.AsSpan(i - 3, 3).SequenceEqual("end")) continue;
            var diccionario = latin.LastIndexOf("<<", i, StringComparison.Ordinal);
            var fin = latin.IndexOf("endstream", inicio, StringComparison.Ordinal);
            if (diccionario < 0 || fin < 0 || latin.IndexOf("/FlateDecode", diccionario, i - diccionario, StringComparison.Ordinal) < 0) continue;
            try
            {
                var zlib = new ZLibStream(new MemoryStream(bytes, inicio, fin - inicio), CompressionMode.Decompress);
                if (LeerConTope(zlib, Math.Min(TopeEntrada, tope - total)) is not { } contenido)
                {
                    textos.Add(new(relativa, "", true, AvisoIncompleto));
                    break;
                }
                total += contenido.Length;
                textos.AddRange(Cadenas(new MemoryStream(contenido)).Select(t => new TextoArchivo(relativa, t, true)));
            }
            catch (InvalidDataException)
            {
                // Un flujo roto no para la búsqueda: el resto del PDF se sigue mirando.
            }
        }
        return textos;
    }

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
