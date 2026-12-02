using System.Text.RegularExpressions;

namespace RadarEmpleo.Services.Perfil;

/// <summary>
/// Lo que el perfil entiende como salto de línea, título «# » y sección «## ». Lo comparten
/// <see cref="AnalizadorPerfil"/> (para leer) y <see cref="DocumentoPerfil"/> (para editar), así
/// los dos parten el archivo exactamente igual.
/// </summary>
internal static partial class SintaxisPerfil
{
    /// <summary>Marca de orden de bytes que puede llevar el principio del archivo.</summary>
    public const char Bom = '\uFEFF';

    /// <summary>CRLF, CR o LF (U+2028 no es salto de línea en el perfil).</summary>
    [GeneratedRegex(@"\r\n|\r|\n")]
    public static partial Regex SaltoDeLinea();

    /// <summary>Un «# título» (el grupo 1 es el título).</summary>
    [GeneratedRegex(@"^#(?!#)\s*(.*?)[\s#]*$")]
    public static partial Regex TituloPrincipal();

    /// <summary>Un «## sección» (el grupo 1 es el título de la sección).</summary>
    [GeneratedRegex(@"^##(?!#)\s*(.*?)[\s#]*$")]
    public static partial Regex TituloSeccion();

    /// <summary>Si la línea solo tiene espacios (o nada).</summary>
    public static bool EsVacia(string linea) => linea.Trim().Length == 0;
}
