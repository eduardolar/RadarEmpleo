using System.Text.RegularExpressions;

namespace RadarEmpleo.Domain;

/// <summary>El asunto y el cuerpo que propone la app para un envío; Eduardo los cambia en la vista previa si quiere.</summary>
public sealed record CorreoPropuesto(string Asunto, string Cuerpo);

/// <summary>
/// La plantilla fija del correo de una candidatura (F9, decisión D1): corta, neutra y sin IA. Lo que viene de la
/// candidatura (puesto, empresa) y de la cuenta (nombre) se pasa a una sola línea y sin invisibles, para que lo propuesto
/// pase siempre <see cref="ValidacionCorreo"/>. Pura: sin BD ni reloj.
/// </summary>
public static partial class PlantillaCorreo
{
    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Espacios();

    /// <summary>
    /// Asunto «Candidatura: {puesto} – {nombre}» (recortado a <see cref="ValidacionCorreo.LargoAsunto"/>) y un cuerpo de
    /// presentación que dice qué va adjunto (sin un punto de más tras «S.A.»). Sin <paramref name="nombreRemitente"/>, el
    /// asunto va sin nombre y la firma queda en «Un saludo.».
    /// </summary>
    /// <param name="nombreRemitente">El nombre de la cuenta conectada (<c>displayName</c>), o null si no se sabe.</param>
    /// <param name="conCarta">Si la carta de presentación va adjunta.</param>
    /// <exception cref="ArgumentException">Sin puesto o sin empresa (siempre los tiene una candidatura).</exception>
    public static CorreoPropuesto Proponer(string puesto, string empresa, string? nombreRemitente, bool conCarta)
    {
        var elPuesto = UnaLinea(puesto);
        var laEmpresa = UnaLinea(empresa);
        ArgumentException.ThrowIfNullOrWhiteSpace(elPuesto, nameof(puesto));
        ArgumentException.ThrowIfNullOrWhiteSpace(laEmpresa, nameof(empresa));
        var nombre = UnaLinea(nombreRemitente ?? "");

        var asunto = nombre.Length == 0 ? $"Candidatura: {elPuesto}" : $"Candidatura: {elPuesto} – {nombre}";
        var adjuntos = conCarta ? "mi CV y mi carta de presentación" : "mi CV";
        var firma = nombre.Length == 0 ? "Un saludo." : $"Un saludo,\n{nombre}";
        var punto = laEmpresa.EndsWith('.') ? "" : ".";
        var cuerpo = $"Hola:\n\nOs escribo para presentar mi candidatura al puesto de {elPuesto} en {laEmpresa}{punto} " +
                     $"Adjunto {adjuntos}.\n\nQuedo a vuestra disposición.\n\n{firma}";
        return new CorreoPropuesto(Textos.Recortar(asunto, ValidacionCorreo.LargoAsunto).TrimEnd(),
            Textos.Recortar(cuerpo, ValidacionCorreo.LargoCuerpo));
    }

    /// <summary>Sin invisibles ni controles, con los saltos y los espacios seguidos como un solo espacio.</summary>
    private static string UnaLinea(string texto) => Espacios().Replace(Textos.QuitarInvisibles(texto), " ").Trim();
}
