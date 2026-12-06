using System.Globalization;

namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// Un aviso del log que alguien de fuera puede provocar en bucle (un 401 del remoto, un 403 de un canal): sale como mucho
/// uno cada <see cref="Intervalo"/>, y el siguiente dice cuántos se han callado (<see cref="Sufijo"/>). Sin reloj propio:
/// quien lo usa le pasa la hora de su <c>IClock</c>. Seguro entre hilos.
/// </summary>
public sealed class AvisosLimitados
{
    /// <summary>Como mucho un aviso por este intervalo.</summary>
    public static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(1);

    private readonly Lock _cerrojo = new();
    private DateTime? _ultimo;
    private int _callados;

    /// <summary>
    /// ¿Toca escribir el aviso a las <paramref name="ahoraUtc"/>? Si toca, <paramref name="callados"/> dice cuántos se han
    /// callado desde el anterior; si no, este se cuenta entre ellos.
    /// </summary>
    public bool Toca(DateTime ahoraUtc, out int callados)
    {
        lock (_cerrojo)
        {
            if (_ultimo is { } anterior && ahoraUtc - anterior < Intervalo)
            {
                _callados++;
                callados = 0;
                return false;
            }
            _ultimo = ahoraUtc;
            callados = _callados;
            _callados = 0;
            return true;
        }
    }

    /// <summary>Lo que se añade al final del aviso: nada, o « Y N más sin avisar desde el aviso anterior.».</summary>
    public static string Sufijo(int callados) => callados == 0 ? "" : $" Y {callados} más sin avisar desde el aviso anterior.";

    /// <summary>
    /// Un texto de la petición (la ruta, ya descodificada) para el log: sin caracteres de control, separadores de línea o
    /// de párrafo ni caracteres de formato (como el que invierte el texto), que podrían partir la línea o fingir otra.
    /// </summary>
    public static string ParaLog(string? texto) =>
        texto is null ? "" : texto.Any(Fuera) ? string.Concat(texto.Where(c => !Fuera(c))) : texto;

    private static bool Fuera(char c) => char.IsControl(c)
        || char.GetUnicodeCategory(c) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
            or UnicodeCategory.Format;
}
