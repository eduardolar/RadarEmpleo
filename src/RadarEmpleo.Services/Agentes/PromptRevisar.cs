using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Agentes;

/// <summary>Lo que va al prompt de Revisar. Todo lo da la app: nada sale del cuerpo de una petición.</summary>
/// <param name="Modalidad">Ya en texto («Híbrido (2 días en Madrid)»).</param>
/// <param name="TextoOferta">El texto descargado por la app (o el pegado en la ficha), o null si no se ha podido leer.</param>
/// <param name="Encaje">El del análisis de encaje, ya en texto («Medio»).</param>
/// <param name="CvPartida">Los tramos del CV del que partió el redactor, en el orden del documento: con el perfil, lo único
/// que prueba lo que la persona tiene.</param>
/// <param name="Cv">Los del CV que se va a enviar, con los cambios ya puestos: los mismos identificadores y en el mismo orden
/// que <paramref name="CvPartida"/>.</param>
/// <param name="CartaPartida">Los de la carta de partida, o null si no se pide carta. No van al prompt (no prueban nada):
/// sirven para saber qué tramos de la carta son fijos.</param>
/// <param name="Carta">Los de la carta que se va a enviar; null si y solo si <paramref name="CartaPartida"/> lo es.</param>
/// <param name="Cambios">Lo que el redactor dice que ha cambiado (su lista <c>cambios</c>), o null.</param>
/// <param name="OfertaRecortada">La descarga solo trajo el principio de la página.</param>
/// <param name="OfertaPegada">El texto de la oferta lo ha pegado la persona en la ficha.</param>
public sealed record DatosRevisar(
    string Empresa,
    string Puesto,
    string? Enlace,
    string? Ubicacion,
    string? Modalidad,
    string? TextoOferta,
    string? Encaje,
    string? Pega,
    string? Analisis,
    string Perfil,
    IReadOnlyList<TramoRedactar> CvPartida,
    IReadOnlyList<TramoRedactar> Cv,
    IReadOnlyList<TramoRedactar>? CartaPartida = null,
    IReadOnlyList<TramoRedactar>? Carta = null,
    IReadOnlyList<string>? Cambios = null,
    bool OfertaRecortada = false,
    bool OfertaPegada = false);

/// <summary>
/// Monta el prompt de Revisar con su plantilla embebida y <see cref="PlantillaPrompt.RellenarPorSecciones"/>: la ficha, la
/// oferta, el análisis de encaje, el perfil, los tramos del CV de partida, los del CV y la carta que se van a enviar y los
/// cambios que cuenta el redactor van cada uno en su bloque, con una clave distinta por bloque y por revisión. Los tramos se
/// enseñan como en Redactar (<see cref="PromptRedactar.Tramos"/>), así que lo que el revisor cita es lo que ve. Salvo por las
/// claves, es pura.
/// </summary>
public static class PromptRevisar
{
    /// <summary>Cuántos cambios del redactor entran como mucho (los de su esquema) y el largo de cada uno.</summary>
    public const int MaximoCambios = 10;
    public const int LargoCambio = 300;
    public const int LargoCambios = MaximoCambios * (LargoCambio + 3);

    public const string OfertaSinLeer = "no se ha podido leer: revisa con la ficha y el análisis";
    public const string SinCarta = "(sin carta)";
    public const string LecturaSinCarta = "no se pide carta: no hay fallos de la carta";
    public const string SinCambios = "(no dice)";
    public const string LecturaSinCambios = "no dice ninguno";

    /// <param name="nuevaClave">De dónde salen las claves de los bloques; por defecto, al azar (los tests ponen las suyas).</param>
    /// <exception cref="ArgumentException">Los tramos no valen (<see cref="Tramos"/>): son errores de código, porque los
    /// numera la app.</exception>
    public static string Montar(DatosRevisar datos, Func<string>? nuevaClave = null)
    {
        var (cv, carta) = Tramos(datos);
        var cambios = (datos.Cambios ?? []).Select(c => PlantillaPrompt.Normalizar(c, unaLinea: true, neutralizar: false))
            .Where(c => c.Length > 0).Take(MaximoCambios).Select(c => "- " + Textos.Recortar(c, LargoCambio)).ToList();
        var (textoCambios, _) = PromptRedactar.Lineas(cambios, LargoCambios);

        var valores = PromptRedactar.DatosCandidatura(datos.Empresa, datos.Puesto, datos.Enlace, datos.Ubicacion, datos.Modalidad,
            datos.TextoOferta, datos.OfertaRecortada, datos.OfertaPegada, OfertaSinLeer, datos.Encaje, datos.Pega, datos.Analisis, datos.Perfil);
        valores["lecturaCvPartida"] = new(cv.LecturaPartida, 200);
        valores["cvPartida"] = new(cv.Partida, PromptRedactar.LargoDocumento, UnaLinea: false);
        valores["lecturaCv"] = new(cv.LecturaAnterior, 200);
        valores["cv"] = new(cv.Anterior, PromptRedactar.LargoDocumento, UnaLinea: false);
        valores["lecturaCarta"] = new(carta?.LecturaAnterior ?? LecturaSinCarta, 200);
        valores["carta"] = new(carta?.Anterior ?? SinCarta, PromptRedactar.LargoDocumento, UnaLinea: false);
        valores["lecturaCambios"] = new(cambios.Count == 0 ? LecturaSinCambios : $"los {cambios.Count}: los cuenta el redactor y no prueban nada", 200);
        valores["cambios"] = new(cambios.Count == 0 ? SinCambios : textoCambios, LargoCambios, UnaLinea: false);
        return PlantillaPrompt.RellenarPorSecciones(Prompts.Plantilla(DefinicionesTareas.Revisar), valores, nuevaClave);
    }

    /// <summary>
    /// Los tramos del CV y de la carta tal como van al prompt (los que se van a enviar son la «versión anterior» de
    /// <see cref="PromptRedactar.Tramos"/>), y en <see cref="TramosPrompt.Ofrecidos"/> los que el redactor podría cambiar en
    /// una corrección: un fallo en cualquier otro no lo puede arreglar.
    /// </summary>
    /// <exception cref="ArgumentException">Como en <see cref="PromptRedactar.Tramos"/>, o hay carta sin carta de partida o al revés.</exception>
    public static (TramosPrompt Cv, TramosPrompt? Carta) Tramos(DatosRevisar datos)
    {
        if ((datos.Carta is null) != (datos.CartaPartida is null))
            throw new ArgumentException("La carta y la carta de partida van juntas.", nameof(datos));
        return (PromptRedactar.Tramos(datos.CvPartida, datos.Cv),
            datos.Carta is null ? null : PromptRedactar.Tramos(datos.CartaPartida!, datos.Carta));
    }
}
