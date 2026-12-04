using System.Security.Cryptography;
using System.Text;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Curriculum;

/// <summary>
/// Lo que comparten quien lee los textos de Curriculum (<see cref="LectorCurriculum"/>) y quien escribe el perfil
/// (<see cref="EscritorPerfil"/>): leer los bytes sin bloquear a nadie, su hash y pasarlos a texto sin estropear las letras.
/// </summary>
public static class TextoCurriculum
{
    private const int TamanoBufer = 4096;

    // Todas estrictas: un archivo guardado en Windows-1252 (o con bytes sueltos, o una mitad de par UTF-16 suelta) no se
    // lee a medias con «�» en las tildes. No se usa StreamReader: al ver un BOM cambia a su codificación, que no es estricta.
    private static readonly UTF8Encoding Utf8Estricto = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly UnicodeEncoding Utf16LeEstricto = new(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true);
    private static readonly UnicodeEncoding Utf16BeEstricto = new(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true);
    private static readonly UTF32Encoding Utf32LeEstricto = new(bigEndian: false, byteOrderMark: false, throwOnInvalidCharacters: true);
    private static readonly UTF32Encoding Utf32BeEstricto = new(bigEndian: true, byteOrderMark: false, throwOnInvalidCharacters: true);

    /// <summary>
    /// El archivo entero de una vez (el registro ronda los 140 KB), para que el texto y su hash salgan de la misma
    /// lectura. Se abre compartido: Eduardo o un agente pueden tenerlo abierto, guardarlo o sustituirlo mientras tanto.
    /// </summary>
    /// <param name="nombre">Cómo se llama en los mensajes (sin ruta).</param>
    /// <exception cref="ReglaNegocioException">No está o no se puede leer.</exception>
    public static async Task<byte[]> LeerBytesAsync(string ruta, string nombre, CancellationToken cancelacion = default)
    {
        if (!File.Exists(ruta))
            throw new ReglaNegocioException(RutasCurriculum.MensajeSinArchivo(nombre));

        try
        {
            await using var fichero = new FileStream(ruta, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, TamanoBufer, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var memoria = new MemoryStream();
            await fichero.CopyToAsync(memoria, cancelacion);
            return memoria.ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ReglaNegocioException($"No se ha podido leer {nombre}. Vuelve a intentarlo en un momento.");
        }
    }

    /// <summary>SHA-256 en hexadecimal y minúsculas.</summary>
    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>El aviso de un archivo que no se puede leer sin estropear las letras.</summary>
    public static string MensajeNoUtf8(string nombre) =>
        $"{nombre} no está guardado en UTF-8 y se perderían las tildes y las eñes. Guárdalo con la codificación UTF-8 y vuelve a intentarlo.";

    /// <summary>
    /// Por qué no se puede editar en la app un perfil que no está en UTF-8 (aunque se lea, como el UTF-16): dicho para
    /// quien no sabe de codificaciones.
    /// </summary>
    public const string MensajePerfilNoUtf8 =
        "El archivo del perfil está guardado en un formato que estropearía las tildes y las eñes, así que no se puede editar aquí. Pide al equipo /empleo que lo arregle.";

    /// <summary>
    /// UTF-8, o lo que diga su BOM (UTF-16 del Bloc de notas antiguo, o UTF-32), igual que detectaba StreamReader. Si no es
    /// válido en esa codificación no se adivina otra ni se cambian las letras raras por «�»: se avisa para que lo guarden en UTF-8.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No es texto válido en su codificación.</exception>
    public static string Decodificar(byte[] bytes, string nombre) =>
        DecodificarEstricto(bytes) ?? throw new ReglaNegocioException(MensajeNoUtf8(nombre));

    /// <summary>El texto sin su BOM, o null si no es válido en la codificación que toca.</summary>
    public static string? DecodificarEstricto(byte[] bytes)
    {
        // UTF-32 LE antes que UTF-16 LE: su BOM empieza igual (FF FE).
        var (codificacion, salto) = bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => ((Encoding)Utf8Estricto, 3),
            [0xFF, 0xFE, 0x00, 0x00, ..] => (Utf32LeEstricto, 4),
            [0x00, 0x00, 0xFE, 0xFF, ..] => (Utf32BeEstricto, 4),
            [0xFF, 0xFE, ..] => (Utf16LeEstricto, 2),
            [0xFE, 0xFF, ..] => (Utf16BeEstricto, 2),
            _ => (Utf8Estricto, 0)
        };
        return Decodificar(codificacion, bytes, salto);
    }

    /// <summary>
    /// El texto tal cual solo si es UTF-8; null si está en otra codificación, aunque se pueda leer (UTF-16, UTF-32). Aquí
    /// el BOM NO se quita: se queda como «\uFEFF» al principio (y cualquier otro que hubiera, donde esté), para que
    /// <see cref="CodificarUtf8"/> devuelva exactamente los mismos bytes de lo que no se haya cambiado.
    /// </summary>
    public static string? DecodificarUtf8(byte[] bytes) => Decodificar(Utf8Estricto, bytes, 0);

    /// <summary>Los bytes en UTF-8, sin añadir ni quitar ningún BOM; null si el texto no se puede escribir (una mitad de par suelta).</summary>
    public static byte[]? CodificarUtf8(string texto)
    {
        try
        {
            return Utf8Estricto.GetBytes(texto);
        }
        catch (EncoderFallbackException)
        {
            return null;
        }
    }

    private static string? Decodificar(Encoding codificacion, byte[] bytes, int salto)
    {
        try
        {
            return codificacion.GetString(bytes, salto, bytes.Length - salto);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }
}
