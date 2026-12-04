using System.Net.Mail;
using System.Text.RegularExpressions;

namespace RadarEmpleo.Domain;

/// <summary>
/// Comprueba y normaliza lo que se escribe en la vista previa de un correo (F9): una sola dirección de destino, un asunto
/// de una línea y un cuerpo de texto. Graph recibe JSON y no cabeceras SMTP, pero aun así no se deja pasar nada que pueda
/// colar otro destinatario, una cabecera o texto escondido. Cada fallo lanza <see cref="ValidacionException"/> con su
/// campo (<c>para</c>, <c>asunto</c>, <c>cuerpo</c>), que la API da como 400. Pura: sin BD ni reloj.
/// </summary>
public static partial class ValidacionCorreo
{
    public const int LargoDestino = 254, LargoParteLocal = 64, LargoAsunto = 150, LargoCuerpo = 5000;

    public const string CampoPara = "para", CampoAsunto = "asunto", CampoCuerpo = "cuerpo";

    public const string MensajeSinDestino = "Escribe la dirección a la que se envía el correo.";
    public const string MensajeDestinoNoValido =
        "Escribe una sola dirección de correo, como nombre@empresa.es (sin nombre, espacios, comas ni punto y coma).";
    public const string MensajeDestinoLargo = "La dirección no puede pasar de 254 caracteres.";
    public const string MensajeSinAsunto = "Escribe el asunto del correo.";
    public const string MensajeAsuntoLargo = "El asunto no puede pasar de 150 caracteres.";
    public const string MensajeAsuntoNoValido = "El asunto tiene que ir en una sola línea y sin caracteres invisibles.";
    public const string MensajeSinCuerpo = "Escribe el texto del correo.";
    public const string MensajeCuerpoLargo = "El texto del correo no puede pasar de 5000 caracteres.";
    public const string MensajeCuerpoNoValido = "El texto del correo tiene caracteres de control o que cambian el sentido del texto.";

    // local@dominio.tld en ASCII: la parte local con los caracteres «atom» del RFC 5322 (sin comillas, paréntesis,
    // corchetes, coma, punto y coma, dos puntos ni <>) y sin puntos al principio, al final ni seguidos; el dominio con
    // etiquetas de letras, cifras y guiones (no en los extremos), y al menos un punto antes del TLD, que es de letras.
    [GeneratedRegex(@"^[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+(\.[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+)*@([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Direccion();

    /// <summary>
    /// La dirección de destino, sin espacios alrededor y en minúsculas. En el borrador puede quedar vacía
    /// (<paramref name="obligatoria"/> false: devuelve ""); al enviar, no.
    /// </summary>
    /// <exception cref="ValidacionException">Vacía siendo obligatoria, más larga de <see cref="LargoDestino"/>, con más de
    /// una dirección, con nombre visible, con controles o invisibles, o que no es <c>local@dominio.tld</c>.</exception>
    public static string Destino(string? para, bool obligatoria)
    {
        var destino = (para ?? "").Trim();
        if (destino.Length == 0)
            return obligatoria ? throw new ValidacionException(MensajeSinDestino, CampoPara) : "";
        if (destino.Length > LargoDestino) throw new ValidacionException(MensajeDestinoLargo, CampoPara);
        if (Textos.PrimerInvisible(destino) is not null || !Direccion().IsMatch(destino)
            || destino.IndexOf('@') > LargoParteLocal || !EsDireccionSola(destino))
            throw new ValidacionException(MensajeDestinoNoValido, CampoPara);
        return destino.ToLowerInvariant();
    }

    /// <summary>El asunto sin espacios alrededor: de 1 a <see cref="LargoAsunto"/> caracteres, en una sola línea.</summary>
    /// <exception cref="ValidacionException">Vacío, largo, con saltos de línea (también U+2028 y U+2029), tabuladores,
    /// controles, invisibles o marcas de dirección del texto.</exception>
    public static string Asunto(string? asunto)
    {
        var limpio = (asunto ?? "").Trim();
        if (limpio.Length == 0) throw new ValidacionException(MensajeSinAsunto, CampoAsunto);
        if (limpio.Length > LargoAsunto) throw new ValidacionException(MensajeAsuntoLargo, CampoAsunto);
        if (limpio.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029') || Textos.PrimerInvisible(limpio) is not null)
            throw new ValidacionException(MensajeAsuntoNoValido, CampoAsunto);
        return limpio;
    }

    /// <summary>
    /// El cuerpo con los saltos de línea como <c>\n</c> (<see cref="NormalizarCuerpo"/>): de 1 a <see cref="LargoCuerpo"/>
    /// caracteres. Admite tabuladores, emojis y cualquier letra; los espacios del principio y del final se respetan.
    /// </summary>
    /// <exception cref="ValidacionException">Vacío o solo con espacios, largo, o con controles (salvo <c>\n</c> y
    /// <c>\t</c>) o marcas de dirección del texto.</exception>
    public static string Cuerpo(string? cuerpo)
    {
        var normalizado = NormalizarCuerpo(cuerpo ?? "");
        if (string.IsNullOrWhiteSpace(normalizado)) throw new ValidacionException(MensajeSinCuerpo, CampoCuerpo);
        if (normalizado.Length > LargoCuerpo) throw new ValidacionException(MensajeCuerpoLargo, CampoCuerpo);
        if (normalizado.Any(c => (char.IsControl(c) && c is not ('\n' or '\t')) || EsMarcaDeDireccion(c)))
            throw new ValidacionException(MensajeCuerpoNoValido, CampoCuerpo);
        return normalizado;
    }

    /// <summary>
    /// Todos los saltos pasan a <c>\n</c>: <c>\r\n</c>, los <c>\r</c> sueltos y los que .NET también cuenta como salto
    /// (<see cref="string.ReplaceLineEndings(string)"/>: U+0085, U+2028, U+2029 y el salto de página).
    /// </summary>
    public static string NormalizarCuerpo(string cuerpo) => cuerpo.ReplaceLineEndings("\n");

    /// <summary>
    /// Segunda opinión de <see cref="MailAddress"/>: tiene que entenderla como una dirección sin nombre visible y
    /// devolverla tal cual (la expresión regular ya ha descartado comas, comillas y <c>&lt;&gt;</c>).
    /// </summary>
    private static bool EsDireccionSola(string destino) =>
        MailAddress.TryCreate(destino, out var direccion) && direccion.DisplayName.Length == 0
        && string.Equals(direccion.Address, destino, StringComparison.Ordinal);

    /// <summary>Las marcas y los aislamientos bidireccionales (ALM, LRM, RLM, LRE…RLO, LRI…PDI).</summary>
    private static bool EsMarcaDeDireccion(char c) => c is '\u061C' or '\u200E' or '\u200F'
        or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');
}
