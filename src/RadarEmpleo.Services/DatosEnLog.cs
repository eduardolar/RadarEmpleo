using System.Globalization;
using System.Text.RegularExpressions;

namespace RadarEmpleo.Services;

/// <summary>
/// Lo que se puede escribir en el log de un fallo de archivos sin dejar datos personales: las rutas llevan el usuario de
/// Windows y los nombres de los CV, el de la persona.
/// </summary>
public static partial class DatosEnLog
{
    /// <summary>Lo que queda en el sitio de una ruta.</summary>
    public const string Ruta = "<ruta>";

    /// <summary>Un carácter de una ruta: un apóstrofo solo si no la cierra (le sigue un espacio, un punto o el final).</summary>
    private const string Caracter = @"(?:[^\r\n""'«»<>|]|'(?![\s.]|$))";

    private const string Extensiones = "(?:docx?|pdf|json|log|ps1|txt|md|xml|tmp)";

    // Una ruta absoluta de Windows («C:\…», «C:/…») o de red («\\servidor\…», «//servidor/…», pero no lo que sigue a «https:»):
    // hasta la extensión de un archivo de los que usa la app, o, si no lleva ninguna, hasta el final de la línea o unas
    // comillas (puede llevar espacios). Los mensajes de .NET ponen la ruta entre comillas simples: un apóstrofo la corta
    // si le sigue un espacio, un punto o el final; si no, es parte del nombre («O'Brien»). También los nombres sueltos de
    // los CV y las cartas («CV_…», «Carta_…») con su extensión: llevan el nombre de la persona.
    [GeneratedRegex(@"(?:(?<![A-Za-z])[A-Za-z]:[\\/]|\\\\|(?<![\w:/])//(?=[^/\s]))(?:" + Caracter + @"*?\." + Extensiones + "(?![A-Za-z0-9])|" + Caracter + "*)"
        + @"|(?<!\w)(?:CV|Carta)_[^\r\n""'«»<>|\\/]*?\.(?:docx|pdf|md|txt)(?![A-Za-z0-9])",
        RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RutaAbsoluta();

    /// <summary>
    /// Una dirección de correo para el log sin enseñarla entera: la primera letra y el dominio («e***@dominio.es»). Sin
    /// arroba o vacía, «***».
    /// </summary>
    public static string Correo(string? direccion)
    {
        var arroba = direccion?.LastIndexOf('@') ?? -1;
        return arroba <= 0 ? "***" : $"{direccion![0]}***{direccion[arroba..]}";
    }

    /// <summary>El tipo y el código de un error, sin su mensaje (el de un IOException lleva la ruta): «IOException, 0x80070020».</summary>
    public static string Fallo(Exception error) =>
        string.Create(CultureInfo.InvariantCulture, $"{error.GetType().Name}, 0x{error.HResult:X8}");

    /// <summary>
    /// Todo lo que cuenta un error inesperado (tipo, mensaje, internos y pila), con las rutas cambiadas por <see cref="Ruta"/>:
    /// para los cajones de sastre, donde el tipo y el código no bastan para saber qué ha pasado.
    /// </summary>
    public static string Detalle(Exception error) => SinRutas(error.ToString())!;

    /// <summary>El texto con cada ruta absoluta cambiada por <see cref="Ruta"/>; null si es null.</summary>
    public static string? SinRutas(string? texto)
    {
        if (string.IsNullOrEmpty(texto)) return texto;
        try
        {
            return RutaAbsoluta().Replace(texto, Ruta);
        }
        catch (RegexMatchTimeoutException)
        {
            return Ruta;
        }
    }
}
