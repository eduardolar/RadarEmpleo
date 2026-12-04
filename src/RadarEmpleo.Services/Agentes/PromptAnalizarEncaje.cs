namespace RadarEmpleo.Services.Agentes;

/// <summary>Lo que va al prompt de AnalizarEncaje: la ficha, el texto de la oferta y el perfil de búsqueda.</summary>
/// <param name="Modalidad">Ya en texto («Híbrido (2 días en Madrid)»).</param>
/// <param name="TextoOferta">El texto descargado por la app (o el pegado en la ficha), o null si no se ha podido leer.</param>
/// <param name="OfertaRecortada">La descarga solo trajo el principio de la página.</param>
/// <param name="AvisoOferta">Lo que la app sabe de la oferta y Claude debe tener en cuenta (por ejemplo, que no sabe si sigue abierta).</param>
/// <param name="OfertaPegada">El texto no lo ha descargado la app: lo ha pegado la persona en la ficha.</param>
public sealed record DatosAnalisisEncaje(
    string Empresa,
    string Puesto,
    string? Enlace,
    string? Ubicacion,
    string? Modalidad,
    string? TextoOferta,
    string Perfil,
    bool OfertaRecortada = false,
    string? AvisoOferta = null,
    bool OfertaPegada = false);

/// <summary>
/// Monta el prompt de AnalizarEncaje con su plantilla embebida y <see cref="PlantillaPrompt.RellenarPorSecciones"/>: la
/// ficha, la oferta y el perfil van cada uno en su bloque, con una clave distinta por bloque y por análisis. Salvo por esas
/// claves, es pura: la usan el manejador y el evaluador del acierto (PR 6 de la F7b), para que los dos midan el mismo prompt.
/// </summary>
public static class PromptAnalizarEncaje
{
    /// <summary>Largo máximo del texto de la oferta en el prompt (unos 6.000 tokens).</summary>
    public const int LargoOferta = 20_000;

    /// <summary>Largo máximo del perfil de búsqueda en el prompt.</summary>
    public const int LargoPerfil = 20_000;

    public const string OfertaSinLeer = "no se ha podido leer: analiza con los datos de la ficha y dilo";
    public const string OfertaEntera = "descargada por la app";
    public const string OfertaRecortada = "descargada por la app; solo el principio, la página era muy larga";
    public const string OfertaPegada = "pegada en la ficha por la persona";
    public const string OfertaPegadaRecortada = "pegada en la ficha por la persona; solo el principio, era muy larga";
    public const string PerfilEntero = "completo";
    public const string PerfilRecortado = "solo el principio: el archivo es más largo de lo que cabe aquí";

    /// <summary>
    /// Lo que dice el título del bloque de la oferta (el mismo en AnalizarEncaje, Redactar y Revisar): si no se ha podido
    /// leer, si la ha descargado la app o la ha pegado la persona, y si solo entra el principio.
    /// </summary>
    /// <param name="oferta">El texto ya normalizado, tal como entraría.</param>
    internal static string Lectura(string oferta, bool recortada, bool pegada, string sinLeer) =>
        oferta.Length == 0 ? sinLeer
        : recortada || oferta.Length > LargoOferta ? (pegada ? OfertaPegadaRecortada : OfertaRecortada)
        : pegada ? OfertaPegada : OfertaEntera;

    /// <param name="nuevaClave">De dónde salen las claves de los bloques; por defecto, al azar (los tests ponen las suyas).</param>
    public static string Montar(DatosAnalisisEncaje datos, Func<string>? nuevaClave = null)
    {
        // Se mide lo que de verdad entraría (sin invisibles y con NFKC, que puede alargarlo): el aviso de «solo el
        // principio» sale justo cuando la plantilla recorta, ni un carácter antes ni uno después.
        var oferta = PlantillaPrompt.Normalizar(datos.TextoOferta, unaLinea: false, neutralizar: false);
        var perfil = PlantillaPrompt.Normalizar(datos.Perfil, unaLinea: false, neutralizar: false);
        var leida = oferta.Length > 0;
        var lectura = Lectura(oferta, datos.OfertaRecortada, datos.OfertaPegada, OfertaSinLeer);
        if (datos.AvisoOferta is { Length: > 0 } aviso) lectura += $"; aviso de la app: {aviso}";

        return PlantillaPrompt.RellenarPorSecciones(Prompts.Plantilla(DefinicionesTareas.AnalizarEncaje), new Dictionary<string, DatoPrompt>
        {
            ["empresa"] = new(datos.Empresa, 200),
            ["puesto"] = new(datos.Puesto, 300),
            ["enlace"] = new(PlantillaPrompt.EnlaceSeguro(datos.Enlace), 2000),
            ["ubicacion"] = new(datos.Ubicacion, 200),
            ["modalidad"] = new(datos.Modalidad, 400),
            ["lecturaOferta"] = new(lectura, 500),
            ["oferta"] = new(leida ? oferta : "(sin texto)", LargoOferta, UnaLinea: false),
            ["lecturaPerfil"] = new(perfil.Length > LargoPerfil ? PerfilRecortado : PerfilEntero, 200),
            ["perfil"] = new(perfil, LargoPerfil, UnaLinea: false)
        }, nuevaClave);
    }
}
