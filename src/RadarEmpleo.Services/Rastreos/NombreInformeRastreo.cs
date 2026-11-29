using System.Globalization;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Rastreos;

/// <summary>
/// Nombre del informe de un rastreo lanzado desde la app (función pura: ni disco ni reloj):
/// <c>rastreo_AAAA-MM-DD.md</c> y, si ese día ya hay uno, <c>rastreo_AAAA-MM-DD_2.md</c>, <c>_3</c>…
/// Es el formato que leen <see cref="AnalizadorRastreo"/> y la regla <c>Edit(./rastreos/&lt;nombre&gt;.md)</c>.
/// </summary>
public static class NombreInformeRastreo
{
    /// <summary>Último número que se usa en un mismo día (<c>_999</c>).</summary>
    public const int MaximoPorDia = 999;

    /// <summary>
    /// El primer nombre libre de <paramref name="hoy"/> (día de Madrid). Un nombre está ocupado si en
    /// <paramref name="existentes"/> hay un archivo con ese nombre y cualquier extensión (<c>.md</c>, <c>.json</c>…),
    /// sin distinguir mayúsculas: así cuentan también los que no se han podido leer. Admite nombres sueltos o rutas
    /// («rastreos/rastreo_2026-11-09.md»).
    /// </summary>
    /// <exception cref="ReglaNegocioException">Ese día ya están todos los números ocupados.</exception>
    public static string Siguiente(DateOnly hoy, IEnumerable<string> existentes)
    {
        var ocupados = existentes.Select(SinExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var raiz = "rastreo_" + hoy.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (!ocupados.Contains(raiz)) return raiz + ".md";

        for (var numero = 2; numero <= MaximoPorDia; numero++)
        {
            var nombre = $"{raiz}_{numero.ToString(CultureInfo.InvariantCulture)}";
            if (!ocupados.Contains(nombre)) return nombre + ".md";
        }
        throw new ReglaNegocioException(
            $"Ya hay {MaximoPorDia} informes de rastreo de hoy en la carpeta rastreos: aparta alguno antes de lanzar otro.");
    }

    private static string SinExtension(string ruta)
    {
        var nombre = ruta[(ruta.LastIndexOfAny(['/', '\\']) + 1)..];
        var punto = nombre.LastIndexOf('.');
        return punto < 0 ? nombre : nombre[..punto];
    }
}
