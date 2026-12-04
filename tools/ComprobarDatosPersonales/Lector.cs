using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace RadarEmpleo.ComprobarDatosPersonales;

/// <summary>Un trozo de texto sacado de un archivo. <see cref="Binario"/>: sin números de línea que sirvan.</summary>
public sealed record TextoArchivo(string Origen, string Texto, bool Binario);

/// <summary>
/// Saca el texto que se puede buscar de cada archivo: los de texto, enteros; .docx/.xlsx/.pptx, su XML; .pdf, los
/// metadatos y los flujos FlateDecode; el resto de binarios (PNG, GIF, MP4, la .db de SQLite…), sus cadenas en bruto.
/// </summary>
public static partial class Lector
{
    [GeneratedRegex(@"</(?:w:p|a:p|si|row)>|<w:br/>|<w:tab/>")]
    private static partial Regex FinParrafoXml();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex EtiquetaXml();

    // Lo que no es texto latino (de un binario o de UTF-16 mal alineado) parte las cadenas.
    [GeneratedRegex(@"[^\t\x20-\x7E -ɏ]+")]
    private static partial Regex NoTexto();

    public static IEnumerable<TextoArchivo> Leer(string ruta, string relativa)
    {
        var bytes = File.ReadAllBytes(ruta);
        switch (Path.GetExtension(ruta).ToLowerInvariant())
        {
            case ".docx" or ".xlsx" or ".pptx":
                return Office(relativa, bytes);
            case ".pdf":
                return Pdf(relativa, bytes);
            default:
                return bytes.AsSpan(0, Math.Min(bytes.Length, 8000)).Contains((byte)0)
                    ? [new TextoArchivo(relativa, Cadenas(bytes), true)]
                    : [new TextoArchivo(relativa, new UTF8Encoding(false).GetString(bytes).TrimStart('﻿'), false)];
        }
    }

    /// <summary>
    /// El XML de dentro del zip, dos veces: tal cual (atributos, como los enlaces de los .rels) y sin etiquetas (Word
    /// parte las palabras en varios trozos).
    /// </summary>
    public static IEnumerable<TextoArchivo> Office(string relativa, byte[] bytes)
    {
        var textos = new List<TextoArchivo>();
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes));
            foreach (var entrada in zip.Entries.Where(e => e.FullName.EndsWith(".xml") || e.FullName.EndsWith(".rels")))
            {
                using var lector = new StreamReader(entrada.Open(), Encoding.UTF8);
                var xml = lector.ReadToEnd();
                var origen = $"{relativa}!{entrada.FullName}";
                textos.Add(new(origen, xml, true));
                textos.Add(new(origen, WebUtility.HtmlDecode(EtiquetaXml().Replace(FinParrafoXml().Replace(xml, "\n"), "")), true));
            }
        }
        catch (InvalidDataException)
        {
            textos.Add(new(relativa, Cadenas(bytes), true));
        }
        return textos;
    }

    /// <summary>El PDF en bruto (metadatos y texto sin comprimir) y cada flujo FlateDecode descomprimido.</summary>
    public static IEnumerable<TextoArchivo> Pdf(string relativa, byte[] bytes)
    {
        var textos = new List<TextoArchivo> { new(relativa, Cadenas(bytes), true) };
        var latin = Encoding.Latin1.GetString(bytes);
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
                using var zlib = new ZLibStream(new MemoryStream(bytes, inicio, fin - inicio), CompressionMode.Decompress);
                using var salida = new MemoryStream();
                zlib.CopyTo(salida);
                textos.Add(new(relativa, Cadenas(salida.ToArray()), true));
            }
            catch (InvalidDataException)
            {
                // Un flujo roto no para la búsqueda: el resto del PDF se sigue mirando.
            }
        }
        return textos;
    }

    /// <summary>Las cadenas de un binario leído como UTF-8, Latin-1 y UTF-16 (LE y BE, en las dos alineaciones).</summary>
    public static string Cadenas(byte[] bytes)
    {
        var impar = bytes.Length > 1 ? bytes[1..] : [];
        string[] lecturas =
        [
            Encoding.UTF8.GetString(bytes), Encoding.Latin1.GetString(bytes),
            Encoding.Unicode.GetString(bytes), Encoding.Unicode.GetString(impar),
            Encoding.BigEndianUnicode.GetString(bytes), Encoding.BigEndianUnicode.GetString(impar)
        ];
        return string.Join('\n', lecturas.Select(l => NoTexto().Replace(l, "\n")));
    }
}
