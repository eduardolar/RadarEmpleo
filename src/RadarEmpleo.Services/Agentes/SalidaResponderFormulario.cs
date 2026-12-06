using System.Text.Json;
using System.Text.RegularExpressions;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Comprueba la salida de ResponderFormulario contra su esquema (<c>prompts/responder-formulario.schema.json</c>) y contra
/// los datos que se mandaron, sin BD ni reloj. Si no cumple el esquema (propiedades exactas, tipos y largos), toda la salida
/// es <see cref="MensajesEjecucion.SalidaNoValida"/>. Si lo cumple, cada pregunta queda así:
/// <list type="bullet">
/// <item>De un tema que contesta Eduardo (<see cref="ReglasFormulario.EsTemaSensible"/>): solo si la respuesta es literal una
/// de sus respuestas habituales cuya pregunta tiene todos sus temas (<see cref="ReglasFormulario.Temas"/>), «Revísala» con esa
/// y, como cita, su línea como va en el perfil (para ver de cuál sale); si
/// no, «Necesita tu respuesta» aunque Claude conteste. Igual si es de uno de estos temas la respuesta o la cita, aunque la
/// pregunta no lo sea.</item>
/// <item>Si no, «Propuesta» solo si su <c>cita</c> está en su <c>fuente</c> (en las respuestas habituales, en la respuesta, no
/// en la pregunta; en el perfil, fuera de la sección de las respuestas habituales), la respalda (<see cref="Respalda"/>) y
/// habla de lo que se pregunta (<see cref="HablaDeLaPregunta"/>); si no, «Necesita tu respuesta».</item>
/// <item>Sin respuesta, sin fuente o sin cita, con <c>necesitaTuAyuda</c>, sin contestar, o con un teléfono, un DNI o un
/// correo en la respuesta (<see cref="ReglasFormulario.TieneDatosPersonales"/>): «Necesita tu respuesta».</item>
/// </list>
/// La cita se busca como en <see cref="SalidaRevisar"/>: letra a letra tras dejar los dos textos en una línea, sin
/// invisibles, en NFKC y con los espacios seguidos como uno solo. El motivo siempre es un texto fijo de la app.
/// </summary>
public static partial class SalidaResponderFormulario
{
    public const int LargoRespuesta = 1000, LargoCita = 300, LargoMotivo = 300;

    /// <summary>Las letras que tiene que tener una cita como mínimo (además de dos palabras).</summary>
    public const int LargoMinimoCita = 15;

    public const string MotivoSensible = "Es un tema que contestas tú (salario, datos personales, permisos, consentimientos…).";
    public const string MotivoSinDatos = "No está en tus respuestas habituales, tu perfil ni tu CV.";
    public const string MotivoCitaNoEsta = "Claude no ha podido apoyar su respuesta en tus datos: contéstala tú.";
    public const string MotivoSinContestar = "Claude no la ha contestado.";
    public const string MotivoDatosPersonales = "La respuesta lleva un teléfono, un DNI o un correo: contéstala tú.";
    public const string MotivoSinRelacion = "Lo que cita Claude no habla de lo que se pregunta: contéstala tú.";

    private static readonly string[] CamposSalida = ["respuestas"];
    private static readonly string[] CamposRespuesta = ["numero", "respuesta", "fuente", "cita", "necesitaTuAyuda", "motivo"];

    private sealed record Leida(string? Respuesta, FuenteRespuesta? Fuente, string? Cita, bool NecesitaTuAyuda);

    /// <summary>Lo que se mandó, como se busca la cita: las respuestas habituales, el perfil (sin ellas) y el CV.</summary>
    private sealed record Fuentes(IReadOnlyList<RespuestaHabitualDto> Habituales, string Perfil, string? Cv);

    /// <exception cref="ReglaNegocioException">La salida no cumple el esquema (<see cref="MensajesEjecucion.SalidaNoValida"/>).</exception>
    public static IReadOnlyList<RespuestaFormularioDto> Validar(JsonElement? salida, DatosResponderFormulario datos)
    {
        var leidas = Leer(salida) ?? throw new ReglaNegocioException(MensajesEjecucion.SalidaNoValida);
        var fuentes = new Fuentes(datos.Habituales, SalidaRevisar.Comparable(PromptResponderFormulario.Texto(PerfilSinHabituales(datos.Perfil))),
            datos.Cv is { } cv ? SalidaRevisar.Comparable(PromptResponderFormulario.Texto(cv)) : null);
        return [.. datos.Preguntas.Select((pregunta, i) => Decidir(i + 1, pregunta, leidas.GetValueOrDefault(i + 1), fuentes))];
    }

    /// <summary>«Respuestas propuestas: 3. Revísalas: 1. Necesitan tu respuesta: 2.»</summary>
    public static string Resumen(IReadOnlyList<RespuestaFormularioDto> respuestas) =>
        $"Respuestas propuestas: {Contar(respuestas, EstadoRespuestaFormulario.Propuesta)}. " +
        $"Revísalas: {Contar(respuestas, EstadoRespuestaFormulario.Revisala)}. " +
        $"Necesitan tu respuesta: {Contar(respuestas, EstadoRespuestaFormulario.NecesitaTuRespuesta)}.";

    private static int Contar(IReadOnlyList<RespuestaFormularioDto> respuestas, EstadoRespuestaFormulario estado) =>
        respuestas.Count(r => r.Estado == estado);

    private static RespuestaFormularioDto Decidir(int numero, string pregunta, Leida? leida, Fuentes datos)
    {
        RespuestaFormularioDto Necesita(string motivo) =>
            new(numero, pregunta, EstadoRespuestaFormulario.NecesitaTuRespuesta, null, null, null, motivo);

        if (ReglasFormulario.Temas(pregunta) is { Count: > 0 } temas)
        {
            // Solo lo que él mismo escribió, tal cual, para una pregunta con todos sus temas: Claude no elige ni retoca nada de
            // estos temas, ni contesta el salario con la respuesta habitual del carnet o de la política de privacidad.
            var suya = leida?.Respuesta is { } respuesta
                ? datos.Habituales.FirstOrDefault(h => ReglasFormulario.Temas(h.Pregunta).IsSupersetOf(temas)
                    && SalidaRevisar.Comparable(h.Respuesta) == SalidaRevisar.Comparable(respuesta))
                : null;
            return suya is null
                ? Necesita(MotivoSensible)
                : new(numero, pregunta, EstadoRespuestaFormulario.Revisala, suya.Respuesta, FuenteRespuesta.RespuestasHabituales,
                    PromptResponderFormulario.LineaHabitual(suya), null);
        }
        if (leida is null) return Necesita(MotivoSinContestar);
        if (leida is not { NecesitaTuAyuda: false, Respuesta.Length: > 0, Fuente: { } fuente, Cita: { } cita }) return Necesita(MotivoSinDatos);
        // Segunda barrera: una pregunta sin tema («Cifra anual en euros», suelta detrás de la del salario) puede ser de uno.
        if (ReglasFormulario.EsTemaSensible(leida.Respuesta) || ReglasFormulario.EsTemaSensible(cita)) return Necesita(MotivoSensible);
        if (ReglasFormulario.TieneDatosPersonales(leida.Respuesta)) return Necesita(MotivoDatosPersonales);
        var comparable = SalidaRevisar.Comparable(cita);
        if (!Respalda(comparable, leida.Respuesta)
            || !Fuente(fuente, datos).Any(texto => texto.Contains(comparable, StringComparison.Ordinal)))
            return Necesita(MotivoCitaNoEsta);
        if (!HablaDeLaPregunta(pregunta, comparable, fuente, datos)) return Necesita(MotivoSinRelacion);
        return new(numero, pregunta, EstadoRespuestaFormulario.Propuesta, leida.Respuesta, fuente, comparable, null);
    }

    /// <summary>
    /// ¿Comparte la cita (ya comparable) alguna palabra de contenido con la pregunta (<see cref="Raices"/>)? Con fuente
    /// RespuestasHabituales cuenta también la pregunta de la habitual de la que sale («Carnet de conducir» para «Sí, B y
    /// coche propio.»). Una pregunta sin palabras de contenido («¿Y C#?») no pide nada. Así una cita verdadera pero de otra
    /// cosa («Desarrolladora .NET con 1,5 años» para «¿Has usado Kubernetes?») no respalda la respuesta.
    /// </summary>
    private static bool HablaDeLaPregunta(string pregunta, string cita, FuenteRespuesta fuente, Fuentes datos)
    {
        var dePregunta = Raices(pregunta);
        if (dePregunta.Count == 0) return true;
        var deCita = Raices(cita);
        if (fuente == FuenteRespuesta.RespuestasHabituales)
            foreach (var habitual in datos.Habituales.Where(h => SalidaRevisar.Comparable(h.Respuesta).Contains(cita, StringComparison.Ordinal)))
                deCita.UnionWith(Raices(habitual.Pregunta));
        return dePregunta.Overlaps(deCita);
    }

    /// <summary>
    /// Las raíces de las palabras de contenido del texto: sin tildes ni mayúsculas, enteras aunque lleven «#», «+» o «.»
    /// («c#», «.net», «c++»; sin el punto final de la frase), de 2 letras o más, con alguna letra, sin las vacías
    /// (<see cref="Vacias"/>) y recortadas a sus 5 primeros caracteres («trabajar» y «trabajo» son la misma).
    /// </summary>
    private static HashSet<string> Raices(string texto) =>
    [
        .. Termino().Matches(TextoComparable.Normalizar(texto)).Select(m => m.Value.TrimEnd('.'))
            .Where(p => p.Length >= 2 && p.Any(char.IsLetter) && !Vacias.Contains(p)).Select(p => p[..Math.Min(5, p.Length)])
    ];

    [GeneratedRegex(@"[\p{L}\d#+.]+", RegexOptions.CultureInvariant)]
    private static partial Regex Termino();

    /// <summary>Palabras (sin tildes) que salen en cualquier pregunta o frase y no dicen de qué trata.</summary>
    private static readonly HashSet<string> Vacias = new(
    [
        "de", "el", "la", "lo", "le", "en", "es", "un", "al", "si", "no", "ni", "ha", "he", "se", "te", "me", "mi", "tu", "su", "ya",
        "yo", "que", "con", "los", "las", "les", "del", "una", "uno", "has", "han", "hay", "por", "sin", "ese", "esa", "eso", "esos",
        "esas", "mas", "muy", "sus", "tus", "mis", "nos", "son", "ser", "sea", "fue", "vez", "hoy", "to", "of", "in", "on", "at",
        "is", "it", "be", "do", "an", "as", "or", "if", "we", "us", "my", "by", "the", "and", "you", "are", "was", "can", "did",
        "for", "how", "any", "our", "had", "who", "why", "its", "yes", "not", "but", "all", "use",
        "cual", "cuales", "como", "donde", "cuando", "cuanto", "cuanta", "cuantos", "cuantas", "tienes", "tiene", "tienen", "tener",
        "tengo", "quieres", "quiere", "puedes", "puede", "podrias", "podria", "estas", "esta", "este", "esto", "estos", "estan",
        "eres", "seria", "serias", "estarias", "algun", "alguna", "alguno", "algunas", "algunos", "sobre", "para", "desde", "hasta",
        "entre", "hacia", "segun", "nuestro", "nuestra", "nuestros", "nuestras", "usted", "ustedes", "otro", "otra", "otros",
        "otras", "todo", "toda", "todos", "todas", "cada", "porque", "pero", "tambien", "mucho", "mucha", "muchos", "muchas", "poco",
        "menos", "algo", "nada", "hecho", "sido", "haber", "hemos", "cuentanos", "cuentanoslo", "indica", "indique", "describe",
        "explica", "favor", "dispuesto", "dispuesta", "what", "which", "when", "where", "have", "does", "your", "with", "that",
        "this", "there", "would", "could", "should", "about", "from", "into", "they", "them", "been", "were", "will", "much",
        "many", "some", "tell", "please", "more"
    ], StringComparer.Ordinal);

    /// <summary>
    /// ¿Puede la cita (ya comparable) respaldar la respuesta? Con <see cref="LargoMinimoCita"/> letras y dos palabras como
    /// mínimo («Sí», «Málaga» o «.NET» están en cualquier perfil), y con todos los números de la respuesta: un «25.000 €» no
    /// se apoya en una cita que dice «22.000», ni «15 años» en una que dice «1,5» (<see cref="Numeros"/>).
    /// </summary>
    private static bool Respalda(string cita, string respuesta) =>
        cita.Count(char.IsLetter) >= LargoMinimoCita
        && cita.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2
        && Numeros(SalidaRevisar.Comparable(respuesta)).IsSubsetOf(Numeros(cita));

    /// <summary>
    /// Los números del texto sin separadores de miles (un punto o una coma seguido de tres cifras justas) y con la coma como
    /// separador decimal: «22.000», «22,000» y «22000» son el mismo, y «1,5» y «1.5» también, pero «1,5» y «15» no.
    /// </summary>
    private static HashSet<string> Numeros(string texto) =>
    [
        .. Numero().Matches(texto).Select(m => Miles().Replace(m.Value, "").Replace('.', ',')),
        // Y los números en letra (EnLetra): «Diez años» necesita un «10» o un «diez» en la cita.
        .. Palabra().Matches(TextoComparable.Normalizar(texto)).Select(m => EnLetra.GetValueOrDefault(m.Value)).OfType<string>(),
        // «un» y «una» solo son un número delante de una unidad de tiempo («un año»); «un coche propio» no lleva ninguno.
        .. UnaUnidad().IsMatch(TextoComparable.Normalizar(texto)) ? ["1"] : Array.Empty<string>()
    ];

    [GeneratedRegex(@"\bun[ao]? (año|mes|semana|dia|year|month)", RegexOptions.CultureInvariant)]
    private static partial Regex UnaUnidad();

    /// <summary>
    /// Los números en letra, ya sin tildes: del 1 al 29 («uno», «veintiún»…; «un» y «una», solo con <see cref="UnaUnidad"/>),
    /// las decenas, «cien» y «mil», y del 1 al 20 en inglés.
    /// </summary>
    private static readonly Dictionary<string, string> EnLetra = CrearEnLetra();

    private static Dictionary<string, string> CrearEnLetra()
    {
        var valores = new Dictionary<string, int>(StringComparer.Ordinal) { ["veintiun"] = 21, ["cien"] = 100, ["mil"] = 1000 };
        void Desde(int primero, int paso, params string[] palabras)
        {
            for (var i = 0; i < palabras.Length; i++) valores[palabras[i]] = primero + paso * i;
        }
        Desde(1, 1, "uno", "dos", "tres", "cuatro", "cinco", "seis", "siete", "ocho", "nueve", "diez", "once", "doce", "trece", "catorce",
            "quince", "dieciseis", "diecisiete", "dieciocho", "diecinueve", "veinte", "veintiuno", "veintidos", "veintitres",
            "veinticuatro", "veinticinco", "veintiseis", "veintisiete", "veintiocho", "veintinueve");
        Desde(30, 10, "treinta", "cuarenta", "cincuenta", "sesenta", "setenta", "ochenta", "noventa");
        Desde(1, 1, "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen",
            "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty");
        return valores.ToDictionary(p => p.Key, p => p.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparer.Ordinal);
    }

    [GeneratedRegex(@"\p{L}+", RegexOptions.CultureInvariant)]
    private static partial Regex Palabra();

    [GeneratedRegex(@"[0-9](?:[0-9.,]*[0-9])?", RegexOptions.CultureInvariant)]
    private static partial Regex Numero();

    [GeneratedRegex(@"[.,](?=[0-9]{3}(?![0-9]))", RegexOptions.CultureInvariant)]
    private static partial Regex Miles();

    /// <summary>
    /// Los textos (ya comparables) en los que puede estar la cita: cada respuesta habitual (sin su pregunta), el perfil (sin
    /// la sección de las respuestas habituales) o el CV.
    /// </summary>
    private static IEnumerable<string> Fuente(FuenteRespuesta fuente, Fuentes datos) => fuente switch
    {
        FuenteRespuesta.RespuestasHabituales => datos.Habituales.Select(h => SalidaRevisar.Comparable(h.Respuesta)),
        FuenteRespuesta.Perfil => [datos.Perfil],
        _ => datos.Cv is { } cv ? [cv] : []
    };

    /// <summary>
    /// El perfil sin su sección «Respuestas habituales de formularios»: también va al prompt como perfil, y con ella la
    /// pregunta de una habitual («¿Aceptas la política de privacidad?») podría ser la cita de cualquier respuesta. Con el
    /// título («# …») y la introducción, como van al prompt.
    /// </summary>
    private static string PerfilSinHabituales(string perfil)
    {
        var analizado = AnalizadorPerfil.Analizar(perfil);
        return string.Join('\n', analizado.Secciones.Where(s => !RespuestasHabituales.EsLaSeccion(s.Titulo))
            .SelectMany(s => new[] { $"## {s.Titulo}", s.Markdown }).Prepend(analizado.Introduccion ?? "").Prepend($"# {analizado.Titulo}"));
    }

    /// <summary>Las respuestas por su número (la primera de cada uno; las de un número que no se preguntó no cuentan), o null.</summary>
    private static Dictionary<int, Leida>? Leer(JsonElement? salida)
    {
        if (salida is not { ValueKind: JsonValueKind.Object } objeto || SalidaRevisar.Campos(objeto, CamposSalida) is not { } campos
            || campos["respuestas"] is not { ValueKind: JsonValueKind.Array } lista || lista.GetArrayLength() > ReglasFormulario.MaximoPreguntas)
            return null;
        var leidas = new Dictionary<int, Leida>();
        try
        {
            foreach (var elemento in lista.EnumerateArray())
            {
                if (elemento.ValueKind != JsonValueKind.Object || SalidaRevisar.Campos(elemento, CamposRespuesta) is not { } c
                    || c["numero"].ValueKind != JsonValueKind.Number || !c["numero"].TryGetInt32(out var numero)
                    || numero is < 1 or > ReglasFormulario.MaximoPreguntas
                    || c["necesitaTuAyuda"].ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                    || !Texto(c["respuesta"], LargoRespuesta, out var respuesta) || !Texto(c["cita"], LargoCita, out var cita)
                    || !Texto(c["motivo"], LargoMotivo, out _) || !Fuente(c["fuente"], out var fuente))
                    return null;
                leidas.TryAdd(numero, new Leida(respuesta, fuente, cita, c["necesitaTuAyuda"].GetBoolean()));
            }
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            // Un sustituto suelto: ni el lector de JSON ni NFKC lo admiten.
            return null;
        }
        return leidas;
    }

    /// <summary>Null o un texto de hasta <paramref name="largo"/> caracteres Unicode; sin invisibles y sin espacios en los extremos.</summary>
    private static bool Texto(JsonElement elemento, int largo, out string? texto)
    {
        texto = null;
        if (elemento.ValueKind == JsonValueKind.Null) return true;
        if (elemento.ValueKind != JsonValueKind.String) return false;
        var crudo = elemento.GetString()!;
        if (crudo.EnumerateRunes().Count() > largo) return false;
        texto = Textos.QuitarInvisibles(crudo).Trim();
        return true;
    }

    /// <summary>Null o uno de los nombres exactos de <see cref="FuenteRespuesta"/>.</summary>
    private static bool Fuente(JsonElement elemento, out FuenteRespuesta? fuente)
    {
        fuente = null;
        if (elemento.ValueKind == JsonValueKind.Null) return true;
        if (elemento.ValueKind != JsonValueKind.String) return false;
        fuente = Enum.GetValues<FuenteRespuesta>().Where(f => f.ToString() == elemento.GetString()).Cast<FuenteRespuesta?>().FirstOrDefault();
        return fuente is not null;
    }
}
