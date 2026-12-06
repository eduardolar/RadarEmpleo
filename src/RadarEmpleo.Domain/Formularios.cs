using System.Text.RegularExpressions;

namespace RadarEmpleo.Domain;

/// <summary>
/// Las preguntas de un formulario de solicitud que Eduardo pega en la hoja (F10b, apartado 3.5 del plan) y los temas que
/// siempre contesta él aunque Claude proponga algo (decisión 8 de Eduardo del 05/12/2026). Funciones puras.
/// </summary>
public static partial class ReglasFormulario
{
    public const int LargoTexto = 4_000, MaximoPreguntas = 30, LargoPregunta = 500;

    /// <summary>El campo del 400.</summary>
    public const string Campo = "preguntas";

    public const string MensajeSinPreguntas = "Pega las preguntas del formulario, una por línea.";
    public const string MensajeDemasiadoLargo = "Las preguntas no pueden pasar de 4.000 caracteres entre todas.";
    public const string MensajeDemasiadas = "Como mucho 30 preguntas de una vez.";

    public static string MensajePreguntaLarga(int numero) => $"La pregunta {numero} no puede pasar de 500 caracteres.";

    /// <summary>
    /// Una pregunta por línea, sin la viñeta o el número del principio («- », «3. », «2) »), sin lo que no se ve y con los
    /// espacios seguidos como uno solo. Las líneas vacías no cuentan.
    /// </summary>
    /// <exception cref="ValidacionException">Sin preguntas, más de <see cref="LargoTexto"/> caracteres, más de
    /// <see cref="MaximoPreguntas"/> preguntas o una de más de <see cref="LargoPregunta"/> (campo <see cref="Campo"/>).</exception>
    public static IReadOnlyList<string> Partir(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) throw new ValidacionException(MensajeSinPreguntas, Campo);
        if (texto.Length > LargoTexto) throw new ValidacionException(MensajeDemasiadoLargo, Campo);
        var preguntas = new List<string>();
        foreach (var linea in Saltos().Split(texto))
        {
            var pregunta = Vineta().Replace(Espacios().Replace(Textos.QuitarInvisibles(linea), " ").Trim(), "");
            if (pregunta.Length == 0) continue;
            if (preguntas.Count == MaximoPreguntas) throw new ValidacionException(MensajeDemasiadas, Campo);
            if (pregunta.Length > LargoPregunta) throw new ValidacionException(MensajePreguntaLarga(preguntas.Count + 1), Campo);
            preguntas.Add(pregunta);
        }
        return preguntas.Count > 0 ? preguntas : throw new ValidacionException(MensajeSinPreguntas, Campo);
    }

    /// <summary>
    /// ¿Es de un tema que Claude nunca contesta (salario, datos personales y legales, salud, consentimientos,
    /// disponibilidad…)? Se busca sin mayúsculas ni tildes (<see cref="TextoComparable"/>), en español y en inglés. Ante la
    /// duda, sí: como mucho, Eduardo contesta una pregunta de más.
    /// </summary>
    public static bool EsTemaSensible(string pregunta) => TemaSensible().IsMatch(TextoComparable.Normalizar(pregunta));

    // Sobre el texto ya sin tildes ni mayúsculas. Las raíces sin «\b» al final cubren el plural y los verbos («aceptas»).
    [GeneratedRegex(@"salari|sueldo|retribu|remunera|\bbruto|pretensiones|expectativa(s)? economica|\bcobrar|"
        + @"discapacidad|minusvalia|diversidad funcional|\bsalud\b|enfermedad|embaraz|baja medica|"
        + @"nacionalidad|\bedad\b|nacimiento|\bgenero\b|\bsexo\b|estado civil|\bhijos\b|religion|\betnia|\braza\b|orientacion sexual|sindica|"
        + @"antecedentes|penales|"
        + @"\bacept|consentimiento|\bconsient|\bautoriz|\brgpd\b|\bgdpr\b|proteccion de datos|privacidad|condiciones de uso|"
        + @"permiso de (trabajo|residencia)|\bvisado|\bvisa\b|patrocin|"
        + @"\bdni\b|\bnie\b|pasaporte|seguridad social|\biban\b|cuenta bancaria|domicilio|direccion postal|\btelefono|\bmovil\b|correo electronico|\be-?mail\b|"
        + @"disponibilidad|incorporacion|preaviso|"
        + @"\bsalary|compensation|\bpay\b|\bwage|disabilit|\bhealth|pregnan|nationality|citizenship|\bage\b|date of birth|\bgender|\bsex\b|"
        + @"marital|\brace\b|ethnic|veteran|criminal|convict|background check|\bconsent|privacy|\bagree|\baccept|"
        + @"work permit|work authori|right to work|sponsor|availability|notice period|start date|\baddress|\bphone",
        RegexOptions.CultureInvariant)]
    private static partial Regex TemaSensible();

    [GeneratedRegex(@"\r\n?|[\n\u000B\u000C\u0085\u2028\u2029]", RegexOptions.CultureInvariant)]
    private static partial Regex Saltos();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Espacios();

    // «- », «* », «• », «3. », «12) » al principio (o solos en la línea): no son parte de la pregunta.
    [GeneratedRegex(@"^(?:[-*•·]|\d{1,2}[.)])(?:\s+|$)", RegexOptions.CultureInvariant)]
    private static partial Regex Vineta();
}
