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
    /// espacios seguidos como uno solo. Las líneas vacías no cuentan, y las de continuación (<see cref="EsContinuacion"/>) van
    /// con la pregunta de antes.
    /// </summary>
    /// <exception cref="ValidacionException">Sin preguntas, más de <see cref="LargoTexto"/> caracteres, más de
    /// <see cref="MaximoPreguntas"/> preguntas o una de más de <see cref="LargoPregunta"/> (campo <see cref="Campo"/>).</exception>
    public static IReadOnlyList<string> Partir(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) throw new ValidacionException(MensajeSinPreguntas, Campo);
        if (texto.Length > LargoTexto) throw new ValidacionException(MensajeDemasiadoLargo, Campo);
        var preguntas = new List<string>();
        var anterior = "";
        foreach (var linea in Saltos().Split(texto))
        {
            var limpia = Espacios().Replace(Textos.QuitarInvisibles(linea), " ").Trim();
            var pregunta = Vineta().Replace(limpia, "");
            if (pregunta.Length == 0) continue;
            var continua = preguntas.Count > 0 && !char.IsAsciiDigit(limpia[0]) && EsContinuacion(anterior, pregunta, pregunta.Length < limpia.Length);
            anterior = pregunta;
            if (continua) pregunta = $"{preguntas[^1]} {pregunta}";
            else if (preguntas.Count == MaximoPreguntas) throw new ValidacionException(MensajeDemasiadas, Campo);
            else preguntas.Add("");
            if (pregunta.Length > LargoPregunta) throw new ValidacionException(MensajePreguntaLarga(preguntas.Count), Campo);
            preguntas[^1] = pregunta;
        }
        return preguntas.Count > 0 ? preguntas : throw new ValidacionException(MensajeSinPreguntas, Campo);
    }

    /// <summary>
    /// Una línea sin «?» que sigue a la anterior en vez de ser otra pregunta (una con número delante nunca lo es): una
    /// aclaración que empieza por una palabra toda en minúscula o por «Indica», «Especifica», «Cuéntanos»… (aunque lleve
    /// viñeta) o, sin viñeta, una entre paréntesis («(indica una cifra anual)», «(Opcional) …») o una sin «:» ni tema propio
    /// justo detrás de una línea de un tema sensible (<paramref name="anterior"/> es la línea de antes tal cual, no la pregunta ya juntada: así solo se junta una).
    /// Así hereda su tema: la cifra de «Expectativa salarial» sigue siendo del salario. Una etiqueta suelta como «Nivel de
    /// inglés» detrás de «¿Tienes coche?» es otra pregunta.
    /// </summary>
    private static bool EsContinuacion(string anterior, string linea, bool conVineta)
    {
        if (linea.Contains('?')) return false;
        if (PrimeraPalabra().Match(linea) is { Success: true } palabra && palabra.Value.All(char.IsLower)) return true;
        if (Aclaracion().IsMatch(TextoComparable.Normalizar(linea))) return true;
        return !conVineta && (linea.StartsWith('(') || (Tema(anterior) is not null && Tema(linea) is null && !linea.Contains(':')));
    }

    // «Opcional» no: «(Opcional)» ya va por el paréntesis, y «Opcional: URL de tu portfolio» es otra pregunta.
    [GeneratedRegex(@"^(?:(?:indica|indique|especifica|especifique|detalla|detalle|cuentanos|cuentanoslo|incluye|incluya|por ejemplo)\b|ej\.|"
        + @"please (specify|indicate|include)\b|e\.g\.)", RegexOptions.CultureInvariant)]
    private static partial Regex Aclaracion();

    // La primera palabra entera: «indica» va en minúscula, «iOS» no.
    [GeneratedRegex(@"^\p{L}+", RegexOptions.CultureInvariant)]
    private static partial Regex PrimeraPalabra();

    /// <summary>
    /// ¿Es de un tema que Claude nunca contesta (salario, datos personales y legales, salud, consentimientos,
    /// disponibilidad…)? Se busca sin mayúsculas ni tildes (<see cref="TextoComparable"/>), en español y en inglés. Ante la
    /// duda, sí: como mucho, Eduardo contesta una pregunta de más.
    /// </summary>
    public static bool EsTemaSensible(string pregunta) => Tema(pregunta) is not null;

    /// <summary>
    /// El tema sensible del texto (el primero que aparece), o null si no es de ninguno.
    /// </summary>
    public static TemaSensible? Tema(string texto)
    {
        var encontrado = TemasSensibles().Match(TextoComparable.Normalizar(texto));
        return encontrado.Success ? TemaDe(encontrado) : null;
    }

    /// <summary>
    /// Todos los temas sensibles del texto (vacío si no es de ninguno). Sirve para no contestar una pregunta con la respuesta
    /// habitual de otra que no cubre todos sus temas: «¿Aceptas un salario de 20.000 €?» no se contesta con la de la
    /// política de privacidad.
    /// </summary>
    public static IReadOnlySet<TemaSensible> Temas(string texto) =>
        TemasSensibles().Matches(TextoComparable.Normalizar(texto)).Select(TemaDe).OfType<TemaSensible>().ToHashSet();

    private static TemaSensible? TemaDe(Match encontrado)
    {
        foreach (var tema in Enum.GetValues<TemaSensible>())
            if (encontrado.Groups[tema.ToString()].Success) return tema;
        return null;
    }

    /// <summary>
    /// ¿Lleva el texto un teléfono (9 cifras o más, con hasta tres espacios, puntos, guiones, rayas, barras o paréntesis entre
    /// ellas), un DNI o NIE (con o sin puntos, y con o sin guion, punto o espacio antes de la letra), un correo o una dirección
    /// (calle, avenida, plaza o paseo con su código postal)? Se mira sin invisibles y en NFKC, para que unas cifras de ancho
    /// completo no se escapen. Una respuesta así la contesta Eduardo aunque la pregunta no fuera de un tema sensible.
    /// </summary>
    public static bool TieneDatosPersonales(string texto) =>
        DatosPersonales().IsMatch(Textos.QuitarInvisibles(texto).Normalize(System.Text.NormalizationForm.FormKC));

    private const string LetraDni = @"(?:[.\-]?[a-z]|[ .\-]?(?-i:[A-HJ-NP-TV-Z]))\b";

    // Los separadores del teléfono no son cifras: cada vuelta come una cifra y no hay formas distintas de partirlo (sin ReDoS).
    // La letra del DNI o NIE va pegada (o tras un punto o guion) en cualquier caja; tras un espacio, solo en mayúscula y de
    // las que usa el DNI: así «De 1.000.000 a 2.000.000» o «1.500.000 y 2.000.000» no cuentan.
    [GeneratedRegex(@"\+?\(?\d(?:[ .\-()/‐-―]{0,3}\d){8,}|\b(?:\d{1,2}\.?\d{3}\.?\d{3}|[XYZ][ .\-]?\d{7})" + LetraDni
        + @"|[^\s@]+@[^\s@]+\.[^\s@]+"
        + @"|(?:\b(?:calle|avda|avenida|plaza|paseo)\b|\bc/)[^\n]{1,80}?\b\d{5}\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DatosPersonales();

    // Sobre el texto ya sin tildes ni mayúsculas, un grupo por tema (con el nombre de TemaSensible). Las raíces sin «\b» al
    // final cubren el plural y los verbos («aceptas»). Los lookarounds quitan lo técnico: «alta disponibilidad», «race
    // condition», «procesos hijos», «pruebas de aceptación», «Saga compensation», «pagos con Visa», «envíos de correo»…
    [GeneratedRegex(@"(?<Salario>salari|sueldo|retribu|remunera|\bbruto|pretension|expectativas? economica|\bcobrar|"
        + @"(esperas|quieres|pretendes|deseas) ganar|\btarifa|rango economico|"
        + @"\bsalary|(?<!saga )compensation|\bpay\b|\bwage|(daily|hourly|day) rate|expect(ing)? to earn)"
        + @"|(?<Disponibilidad>disponibilidad para|(?<!alta )disponibilidad|\bincorpor(?!ad[oa]s?\b)|preaviso|cuando (puedes|podrias) (empezar|comenzar)|"
        + @"fecha de (inicio|incorporacion)|disponible para (empezar|comenzar|incorporarte|viajar)|"
        + @"(?<!high )availability|notice period|start date|when can you start)"
        + @"|(?<Permiso>permiso (de|para) (trabajo|trabajar|residencia)|tarjeta de residencia|autorizad[oa]s? para trabajar|autorizacion (de|para) (trabajo|trabajar)|"
        + @"\bvisado|(?<!(pago|pagos|tarjeta|tarjetas|payment|payments|card|cards) (con |with |de )?)\bvisa\b(?! (y|o|and|or) mastercard)|patrocin|"
        + @"work permit|work authori[sz]ation|authori[sz]ed to work|eligible to work|right to work|sponsor)"
        + @"|(?<Edad>\bedad\b|nacimiento|cuantos años tienes|\bage\b|date of birth|18 or older|over 18|how old)"
        + @"|(?<Salud>discapacidad|minusvalia|diversidad funcional|(tu|estado de|problemas? de) salud|enfermedad|embaraz|baja medica|"
        + @"condicion(es)? medica|disabilit|pregnan|medical condition|health (condition|issue|problem))"
        + @"|(?<Identidad>nacionalidad|\bgenero\b|\bsexo\b|estado civil|(?<!(proceso|procesos|nodo|nodos|hilo|hilos|elemento|elementos) )\bhijos\b|"
        + @"religio|creencias|ideologia|afiliacion politica|\betnia|\braza\b|"
        + @"orientacion sexual|sindica|nationality|citizenship|\bgender|\bsex\b|marital|\brace\b(?! conditions?)|ethnic|\bveteran\b)"
        + @"|(?<Antecedentes>antecedentes|penales|delitos sexuales|\bcondena|criminal|convict|background check)"
        + @"|(?<Consentimiento>(?<!(prueba|pruebas|test|tests|criterio|criterios) de )\bacept|consentimiento|\bconsient|"
        + @"\bautoriz(o|as|a|amos|ar)\b|\brgpd\b|\bgdpr\b|proteccion de datos|privacidad|"
        + @"(conserv|guard|almacen)\w* (tu|tus|su|sus) (cv|curriculum|datos)|"
        + @"condiciones de uso|terminos y condiciones|ceder (tus|mis|los) datos|\bconsent|privacy|\bagree\b|\baccept\b|terms and conditions)"
        + @"|(?<DatosPersonales>\bdni\b|\bnie\b|pasaporte|seguridad social|\biban\b|cuenta bancaria|domicilio|direccion (postal|completa)|"
        + @"tu direccion|(ciudad|lugar) de residencia|ciudad (vives|resides)|codigo postal|donde vives|\btelefono|(numero de|telefono) movil|"
        + @"numero de contacto|nombre completo|nombre y apellidos|como te llamas|"
        + @"(?<!(envio|envios|servidor|servidores|cliente|bandeja|gestor|sistema|sistemas) de )\bcorreo\b|\be-?mail\b|"
        + @"(?<!(ip|mac|memory|web|url) )\baddress|\bphone|zip code|postal code|full name)",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex TemasSensibles();

    [GeneratedRegex(@"\r\n?|[\n\u000B\u000C\u0085\u2028\u2029]", RegexOptions.CultureInvariant)]
    private static partial Regex Saltos();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Espacios();

    // «- », «* », «• », «3. », «12) » al principio (o solos en la línea): no son parte de la pregunta.
    [GeneratedRegex(@"^(?:[-*•·]|\d{1,2}[.)])(?:\s+|$)", RegexOptions.CultureInvariant)]
    private static partial Regex Vineta();
}

/// <summary>Los temas de un formulario que siempre contesta Eduardo (<see cref="ReglasFormulario.Tema"/>).</summary>
public enum TemaSensible
{
    Salario,
    Disponibilidad,
    Permiso,
    Edad,
    Salud,
    Identidad,
    Antecedentes,
    Consentimiento,
    DatosPersonales
}
