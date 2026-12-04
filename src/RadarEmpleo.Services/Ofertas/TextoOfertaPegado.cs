using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Ofertas;

/// <summary>
/// El texto de la oferta que la persona pega en la ficha, listo para guardar: como el de una página descargada
/// (<see cref="HtmlATexto.NormalizarEspacios"/>: sin invisibles ni controles, sin espacios de sobra y como mucho una línea en
/// blanco seguida) y recortado a <see cref="Candidatura.LargoTextoOferta"/> sin partir un emoji. Puro.
/// </summary>
public static class TextoOfertaPegado
{
    /// <summary>El texto normalizado y recortado, o null si no queda nada.</summary>
    public static string? Normalizar(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var limpio = HtmlATexto.NormalizarEspacios(texto);
        if (limpio.Length > Candidatura.LargoTextoOferta) limpio = Textos.Recortar(limpio, Candidatura.LargoTextoOferta).TrimEnd();
        return limpio.Length == 0 ? null : limpio;
    }
}
