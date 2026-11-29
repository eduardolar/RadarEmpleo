using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Rastreos;

/// <summary>
/// Nombre del informe de un rastreo lanzado desde la app (función pura: ni disco ni reloj):
/// <c>rastreo_AAAA-MM-DD.md</c> y, si ese día ya hay uno, <c>rastreo_AAAA-MM-DD_2.md</c>, <c>_3</c>…
/// Es la única regla del nombre: la usan <see cref="AnalizadorRastreo"/> para leerlo y
/// <see cref="Agentes.ConstructorArgumentos"/> para la regla <c>Edit(./rastreos/&lt;nombre&gt;.md)</c>.
/// </summary>
public static partial class NombreInformeRastreo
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

    /// <summary>
    /// El día de un nombre de informe válido (<c>rastreo_AAAA-MM-DD.md</c> o <c>rastreo_AAAA-MM-DD_N.md</c>, con N de 1 a
    /// 999 y sin ceros delante, sin distinguir mayúsculas), o null si no lo es o la fecha no existe. Solo el nombre: sin
    /// carpetas ni nada detrás.
    /// </summary>
    public static DateOnly? Fecha(string? nombre)
    {
        if (nombre is null) return null;
        var coincidencia = Patron().Match(nombre);
        return coincidencia.Success && DateOnly.TryParseExact(coincidencia.Groups[1].Value, "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha)
            ? fecha
            : null;
    }

    /// <summary>
    /// Lo que se apunta en <c>ParametrosJson</c> de la ejecución de un Rastreo: el informe que la app le ha dejado escribir
    /// (<c>{"informe":"rastreo_2026-11-16.md"}</c>). Así, si la ejecución no acaba bien y el archivo se queda en la carpeta,
    /// la app sabe que es suyo y no de la tarea de los lunes.
    /// </summary>
    /// <exception cref="ArgumentException">El nombre no es de los de la app.</exception>
    public static string AParametros(string nombre) => EsValido(nombre)
        ? JsonSerializer.Serialize(new Dictionary<string, string> { [ClaveParametro] = nombre })
        : throw new ArgumentException("El nombre del informe de rastreo no es válido.", nameof(nombre));

    /// <summary>El informe apuntado con <see cref="AParametros"/>, o null si no lo hay o no es un nombre válido.</summary>
    public static string? DeParametros(string? parametrosJson)
    {
        if (string.IsNullOrWhiteSpace(parametrosJson)) return null;
        try
        {
            using var json = JsonDocument.Parse(parametrosJson);
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty(ClaveParametro, out var informe) && informe.ValueKind == JsonValueKind.String
                && informe.GetString() is { } nombre && EsValido(nombre)
                ? nombre
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private const string ClaveParametro = "informe";

    /// <summary>Si <paramref name="nombre"/> es un nombre de informe válido (<see cref="Fecha"/>).</summary>
    public static bool EsValido(string? nombre) => Fecha(nombre) is not null;

    // [0-9] y no \d, que en .NET admite también dígitos de otras escrituras («٢»). \A y \z: ni un salto de línea al final.
    [GeneratedRegex(@"\Arastreo_([0-9]{4}-[0-9]{2}-[0-9]{2})(?:_[1-9][0-9]{0,2})?\.md\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Patron();

    private static string SinExtension(string ruta)
    {
        var nombre = ruta[(ruta.LastIndexOfAny(['/', '\\']) + 1)..];
        var punto = nombre.LastIndexOf('.');
        return punto < 0 ? nombre : nombre[..punto];
    }
}
