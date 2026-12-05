using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Ofertas;

/// <summary>
/// El texto de la oferta que la persona pega en la ficha, listo para guardar: como el de una página descargada
/// (<see cref="HtmlATexto.NormalizarEspacios"/>: sin invisibles ni controles, sin espacios de sobra y como mucho una línea en
/// blanco seguida). No se recorta: si ya limpio pasa de <see cref="Candidatura.LargoTextoOferta"/>, no se guarda, para que
/// el análisis nunca trabaje con media oferta sin que la persona lo sepa. Puro.
/// </summary>
public static class TextoOfertaPegado
{
    public const string MensajeLargo = "El texto es demasiado largo: pega solo el anuncio, sin el resto de la página (máximo 20 000 caracteres).";

    /// <summary>El texto normalizado, o null si no queda nada.</summary>
    /// <exception cref="ValidacionException">Ya normalizado, pasa de <see cref="Candidatura.LargoTextoOferta"/> (campo <c>textoOferta</c>).</exception>
    public static string? Normalizar(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var limpio = HtmlATexto.NormalizarEspacios(texto);
        if (limpio.Length > Candidatura.LargoTextoOferta) throw new ValidacionException(MensajeLargo, "textoOferta");
        return limpio.Length == 0 ? null : limpio;
    }
}
