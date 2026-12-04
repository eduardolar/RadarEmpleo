using System.Globalization;
using System.Text.RegularExpressions;

namespace RadarEmpleo.Domain;

/// <summary>
/// La fecha de la carta de presentación: la de partida trae la del día en que se escribió («Ciudad Real, 16 de octubre de
/// 2026») y la nueva tiene que llevar la de hoy en Madrid. Claude no la puede cambiar (un año hace fijo el tramo,
/// <see cref="ReglasTramo.EsFijo"/>): la cambia la app al escribir la carta.
/// </summary>
public static partial class FechaCarta
{
    private static readonly string[] Meses =
        ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    // Un tramo que es solo la fecha, con el lugar delante si lo lleva («Ciudad Real, », «En Madrid, a ») y un punto final o no.
    // El lugar tiene que acabar en coma: así una frase que acaba en una fecha («trabajo allí desde el 1 de marzo de 2020»)
    // no cuenta.
    [GeneratedRegex(@"^(?<lugar>(?:[^\d,\n]{1,60},\s*(?:a\s+)?)?)\d{1,2}\s+de\s+(?:enero|febrero|marzo|abril|mayo|junio|julio|agosto|septiembre|setiembre|octubre|noviembre|diciembre)\s+de\s+\d{4}(?<fin>\.?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Fecha();

    /// <summary>«4 de diciembre de 2026»: «d de MMMM de yyyy» en español.</summary>
    public static string Texto(DateOnly dia) =>
        $"{dia.Day.ToString(CultureInfo.InvariantCulture)} de {Meses[dia.Month - 1]} de {dia.Year.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// El cambio que pone <paramref name="hoy"/> en la fecha de la carta: el primer tramo de <paramref name="partida"/> que
    /// es solo una fecha «d de MMMM de yyyy» (con el lugar delante, que se queda como está). Null si no hay ninguno, si ya
    /// tiene la de hoy o si <paramref name="cambios"/> ya lo cambia.
    /// </summary>
    /// <param name="partida">Los tramos de la carta de partida.</param>
    /// <param name="cambios">Los cambios que ya lleva la carta.</param>
    /// <param name="hoy">El día de hoy en Madrid (<see cref="ReglasRecordatorio.DiaMadrid"/>).</param>
    public static CambioTramo? Actualizar(IReadOnlyList<Tramo> partida, IReadOnlyCollection<CambioTramo> cambios, DateOnly hoy)
    {
        foreach (var tramo in partida)
        {
            Match encontrada;
            try
            {
                encontrada = Fecha().Match(tramo.Nucleo);
            }
            catch (RegexMatchTimeoutException)
            {
                continue;
            }
            if (!encontrada.Success) continue;
            if (cambios.Any(c => c.Tramo == tramo.Id)) return null;
            var nueva = encontrada.Groups["lugar"].Value + Texto(hoy) + encontrada.Groups["fin"].Value;
            return nueva == tramo.Nucleo ? null : new CambioTramo(tramo.Id, nueva);
        }
        return null;
    }
}
