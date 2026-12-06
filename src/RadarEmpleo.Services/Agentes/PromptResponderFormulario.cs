using System.Globalization;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Lo que va al prompt de ResponderFormulario: la ficha, las preguntas que ha pegado Eduardo (ya partidas por
/// <see cref="ReglasFormulario.Partir"/>), sus respuestas habituales, el perfil y el texto del CV de la solicitud.
/// </summary>
/// <param name="Cv">El texto del .docx del CV de la preparación, o null si no se ha podido leer.</param>
public sealed record DatosResponderFormulario(
    string Empresa,
    string Puesto,
    IReadOnlyList<string> Preguntas,
    IReadOnlyList<RespuestaHabitualDto> Habituales,
    string Perfil,
    string? Cv);

/// <summary>
/// Monta el prompt de ResponderFormulario con su plantilla embebida y <see cref="PlantillaPrompt.RellenarPorSecciones"/>:
/// cada dato en su bloque, con una clave distinta por bloque y por consulta. Las preguntas son texto de una web ajena que
/// Eduardo ha copiado: van numeradas, una por línea, como un dato más. Pura salvo por las claves.
/// </summary>
public static class PromptResponderFormulario
{
    public const int LargoPerfil = PromptAnalizarEncaje.LargoPerfil, LargoCv = 20_000;

    /// <summary>Lo de todas las respuestas habituales: el máximo de su sección, más las viñetas.</summary>
    public const int LargoHabituales = DocumentoPerfil.MaximoCaracteresSeccion + 1_000;

    /// <summary>Las preguntas numeradas: las 4.000 letras pegadas más el número de cada una.</summary>
    public const int LargoPreguntas = ReglasFormulario.LargoTexto + 5 * ReglasFormulario.MaximoPreguntas;

    public const string SinHabituales = "(ninguna)", CvSinLeer = "(no se ha podido leer el CV)";

    /// <param name="nuevaClave">De dónde salen las claves de los bloques; por defecto, al azar (los tests ponen las suyas).</param>
    public static string Montar(DatosResponderFormulario datos, Func<string>? nuevaClave = null)
    {
        var preguntas = string.Join('\n', datos.Preguntas.Select((p, i) => $"{N(i + 1)}. {p}"));
        var habituales = string.Join('\n', datos.Habituales.Select(h => $"- **{h.Pregunta}**: {h.Respuesta}"));
        var perfil = PlantillaPrompt.Normalizar(datos.Perfil, unaLinea: false, neutralizar: false);
        var cv = PlantillaPrompt.Normalizar(datos.Cv, unaLinea: false, neutralizar: false);
        return PlantillaPrompt.RellenarPorSecciones(Prompts.Plantilla(DefinicionesTareas.ResponderFormulario), new Dictionary<string, DatoPrompt>
        {
            ["empresa"] = new(datos.Empresa, 200),
            ["puesto"] = new(datos.Puesto, 300),
            ["lecturaPreguntas"] = new($"{N(datos.Preguntas.Count)}, pegadas por la persona desde el formulario", 100),
            ["preguntas"] = new(preguntas, LargoPreguntas, UnaLinea: false),
            ["lecturaHabituales"] = new(datos.Habituales.Count == 0 ? "no ha escrito ninguna" : $"{N(datos.Habituales.Count)}", 100),
            ["habituales"] = new(datos.Habituales.Count == 0 ? SinHabituales : habituales, LargoHabituales, UnaLinea: false),
            ["lecturaPerfil"] = new(Lectura(perfil, LargoPerfil), 100),
            ["perfil"] = new(perfil, LargoPerfil, UnaLinea: false),
            ["lecturaCv"] = new(cv.Length == 0 ? "no disponible: no lo uses como fuente" : Lectura(cv, LargoCv), 100),
            ["cv"] = new(cv.Length == 0 ? CvSinLeer : cv, LargoCv, UnaLinea: false)
        }, nuevaClave);
    }

    private static string Lectura(string texto, int largo) =>
        texto.Length > largo ? "solo el principio: es más largo de lo que cabe aquí" : "completo";

    private static string N(int numero) => numero.ToString(CultureInfo.InvariantCulture);
}
