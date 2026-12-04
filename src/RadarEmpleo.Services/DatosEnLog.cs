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

    // Una ruta absoluta de Windows («C:\…», «C:/…») o de red («\\servidor\…»): hasta la extensión de un archivo de los que
    // usa la app, o, si no lleva ninguna, hasta el final de la línea o unas comillas (puede llevar espacios). Un apóstrofo
    // la corta: los mensajes de .NET ponen la ruta entre comillas simples.
    [GeneratedRegex(@"(?<![A-Za-z])(?:[A-Za-z]:[\\/]|\\\\)(?:[^\r\n""'«»<>|]*?\.(?:docx?|pdf|json|log|ps1|txt|md|xml|tmp)(?![A-Za-z0-9])|[^\r\n""'«»<>|]*)",
        RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RutaAbsoluta();

    /// <summary>El tipo y el código de un error, sin su mensaje (el de un IOException lleva la ruta): «IOException, 0x80070020».</summary>
    public static string Fallo(Exception error) =>
        string.Create(CultureInfo.InvariantCulture, $"{error.GetType().Name}, 0x{error.HResult:X8}");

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
