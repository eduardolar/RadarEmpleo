using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace RadarEmpleo.Domain;

/// <summary>Un PDF que va adjunto a un envío: el documento de la ficha, su nombre, su tamaño y el SHA-256 de sus bytes.</summary>
/// <param name="Sha256">En hexadecimal (64 caracteres); el de los mismos bytes que se mandan.</param>
public sealed record AdjuntoEnvio(int DocumentoId, string Nombre, long Bytes, string Sha256);

/// <summary>
/// El resumen de lo que se va a enviar (F9): el SHA-256 de un JSON canónico con la cuenta desde la que sale, el destino,
/// el asunto, el cuerpo y los adjuntos (con el hash de su contenido). La vista previa lo enseña con el borrador y «Enviar correo» lo devuelve: si no
/// es el actual (otra pestaña lo ha cambiado, un PDF se ha tocado en disco), no se envía. Puro: sin BD ni reloj.
/// </summary>
public static class ResumenEnvio
{
    // Codificador fijo, para que el resumen no dependa de lo que escape el de por defecto en cada versión de .NET. Escapa
    // lo mínimo (comillas, barra invertida, controles): no sirve para HTML, pero este JSON nunca se pinta.
    private static readonly JsonWriterOptions OpcionesJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// El SHA-256, en hexadecimal en minúsculas, de
    /// <c>{"de":…,"para":…,"asunto":…,"cuerpo":…,"adjuntos":[{"documentoId":…,"nombre":…,"bytes":…,"sha256":…}]}</c>, siempre
    /// con ese orden, sin espacios y con los adjuntos ordenados por <c>documentoId</c>. La cuenta y el destino van sin espacios
    /// alrededor y en minúsculas, el cuerpo con los saltos como <c>\n</c> y los hash de los adjuntos en minúsculas: dos borradores
    /// que se envían igual dan el mismo resumen.
    /// </summary>
    /// <exception cref="ArgumentException">Un adjunto sin nombre, con tamaño negativo, con un hash que no son 64
    /// caracteres hexadecimales o repetido (son fallos de código: los adjuntos los elige el servidor).</exception>
    public static string Hash(string de, string destino, string asunto, string cuerpo, IEnumerable<AdjuntoEnvio> adjuntos)
    {
        ArgumentNullException.ThrowIfNull(de);
        ArgumentNullException.ThrowIfNull(destino);
        ArgumentNullException.ThrowIfNull(asunto);
        ArgumentNullException.ThrowIfNull(cuerpo);
        var ordenados = adjuntos.OrderBy(a => a.DocumentoId).ToList();
        foreach (var adjunto in ordenados) Comprobar(adjunto);
        if (ordenados.Select(a => a.DocumentoId).Distinct().Count() != ordenados.Count)
            throw new ArgumentException("Un documento va adjunto dos veces.", nameof(adjuntos));

        using var memoria = new MemoryStream();
        using (var json = new Utf8JsonWriter(memoria, OpcionesJson))
        {
            json.WriteStartObject();
            json.WriteString("de", de.Trim().ToLowerInvariant());
            json.WriteString("para", destino.Trim().ToLowerInvariant());
            json.WriteString("asunto", asunto);
            json.WriteString("cuerpo", ValidacionCorreo.NormalizarCuerpo(cuerpo));
            json.WriteStartArray("adjuntos");
            foreach (var adjunto in ordenados)
            {
                json.WriteStartObject();
                json.WriteNumber("documentoId", adjunto.DocumentoId);
                json.WriteString("nombre", adjunto.Nombre);
                json.WriteNumber("bytes", adjunto.Bytes);
                json.WriteString("sha256", adjunto.Sha256.ToLowerInvariant());
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        return Convert.ToHexStringLower(SHA256.HashData(memoria.ToArray()));
    }

    /// <summary>¿Son 64 caracteres hexadecimales? (Un hash de SHA-256, en mayúsculas o minúsculas.)</summary>
    public static bool EsHash(string? texto) => texto is { Length: 64 } && texto.All(char.IsAsciiHexDigit);

    /// <summary>
    /// Un nombre de archivo PDF que se puede mandar tal cual: acaba en <c>.pdf</c>, no pasa de
    /// <see cref="Documento.LargoNombreArchivo"/>, sin <c>/ \ : * ? " &lt; &gt; |</c> (nada de carpetas ni lo que
    /// Windows no admite en un nombre), sin controles ni invisibles.
    /// </summary>
    public static bool EsNombrePdf(string? nombre) =>
        nombre is { Length: > 4 and <= Documento.LargoNombreArchivo }
        && nombre.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(nombre[..^4])
        && nombre.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0
        && !nombre.Any(char.IsControl)
        && Textos.PrimerInvisibleSalvoEmoji(nombre) is null;

    private static void Comprobar(AdjuntoEnvio adjunto)
    {
        ArgumentNullException.ThrowIfNull(adjunto);
        if (!EsNombrePdf(adjunto.Nombre))
            throw new ArgumentException("El nombre de un adjunto tiene que ser el de un PDF, sin carpetas ni caracteres de control.",
                nameof(adjunto));
        ArgumentOutOfRangeException.ThrowIfNegative(adjunto.Bytes, nameof(adjunto));
        if (!EsHash(adjunto.Sha256))
            throw new ArgumentException("El hash de un adjunto tiene que ser un SHA-256 en hexadecimal.", nameof(adjunto));
    }
}
