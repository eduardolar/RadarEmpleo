using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RadarEmpleo.Domain;

/// <summary>Qué clase de dato nuevo ha encontrado <see cref="ReglasHechos.Nuevos"/>.</summary>
public enum TipoHechoNuevo
{
    Cifra,
    Cantidad,
    Numero,
    Idioma,
    Nivel,
    DireccionWeb,
    Correo,
    Telefono,
    OtraEmpresa,
    /// <summary>El texto no se ha podido comprobar a tiempo: no se puede dar por bueno.</summary>
    SinComprobar
}

/// <summary>Un dato de un texto que no está en sus fuentes, con el trozo del texto que lo dice y el motivo en lenguaje llano.</summary>
/// <param name="Cita">El trozo del texto, sin invisibles y en NFKC; vacío en <see cref="TipoHechoNuevo.SinComprobar"/>.</param>
public sealed record HechoNuevo(TipoHechoNuevo Tipo, string Cita, string Motivo);

/// <summary>
/// Los hechos de un texto que se pueden comprobar sin IA (cifras, cantidades con su unidad, números con letra, idiomas y
/// sus niveles, direcciones web, correos y nombres de otras empresas) y si ya estaban en otros textos. Lo usan las
/// <see cref="ReglasCandidatura"/> sobre los tramos de un CV y una carta, y <see cref="Nuevos"/> sobre un texto suelto.
/// Tiene las mismas limitaciones que las <see cref="ReglasCandidatura"/>: un dato inventado escrito con palabras (una
/// tecnología, un cargo, «un lustro») no se caza; para eso están las citas y la revisión de Eduardo.
/// </summary>
public static partial class ReglasHechos
{

    // Tope de cada búsqueda: ninguna debería acercarse, pero un texto retorcido no puede dejar colgada la preparación.
    internal const int TopeMs = 2000;
    internal const RegexOptions Opciones = RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;

    // Palabras del nombre de una empresa que no la distinguen: por sí solas no son un resto.
    internal static readonly HashSet<string> PalabrasGenericas = new(StringComparer.Ordinal)
    {
        "grupo", "group", "sistemas", "systems", "software", "soluciones", "solutions", "servicios", "services",
        "consulting", "consultoria", "consultores", "tecnologia", "tecnologias", "technology", "technologies", "tech",
        "digital", "data", "labs", "global", "internacional", "international", "españa", "spain", "iberia", "europe",
        "europa", "banco", "bank", "seguros", "ingenieria", "informatica", "desarrollo", "para", "with", "empresa", "empresas",
        "company", "companies", "compañia", "compania", "corp", "corporation", "corporacion", "sociedad", "inc", "ltd",
    };

    // Palabras corrientes (y de tecnologías) que pueden ser el nombre de una empresa: un nombre hecho solo de estas y de
    // las genéricas no se busca como otra empresa, porque saldría en cualquier CV.
    internal static readonly HashSet<string> PalabrasCorrientes = new(StringComparer.Ordinal)
    {
        "net", "web", "app", "apps", "cloud", "online", "mobile", "smart", "code", "dev", "team", "equipo", "proyecto",
        "proyectos", "talento", "talent", "empleo", "trabajo", "futuro", "nuevo", "nueva", "next", "one", "plus", "pro", "hub",
        "lab", "api", "apis", "sql", "java", "python", "react", "angular", "azure", "aws", "linux", "spring", "agile", "scrum",
        "devops", "backend", "frontend", "fullstack", "remoto", "remote", "madrid", "barcelona", "valencia", "sevilla", "bilbao",
        "malaga", "zaragoza", "el", "la", "los", "las", "de", "del", "y", "the", "and", "of",
    };

    private static readonly Dictionary<string, int> Numeros = new(StringComparer.Ordinal)
    {
        ["un"] = 1, ["uno"] = 1, ["una"] = 1, ["dos"] = 2, ["tres"] = 3, ["cuatro"] = 4, ["cinco"] = 5, ["seis"] = 6,
        ["siete"] = 7, ["ocho"] = 8, ["nueve"] = 9, ["diez"] = 10, ["once"] = 11, ["doce"] = 12, ["trece"] = 13,
        ["catorce"] = 14, ["quince"] = 15, ["dieciseis"] = 16, ["diecisiete"] = 17, ["dieciocho"] = 18,
        ["diecinueve"] = 19, ["veinte"] = 20, ["treinta"] = 30, ["cuarenta"] = 40, ["cincuenta"] = 50, ["sesenta"] = 60,
        ["setenta"] = 70, ["ochenta"] = 80, ["noventa"] = 90, ["cien"] = 100,
        ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8,
        ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["thirteen"] = 13, ["fourteen"] = 14,
        ["fifteen"] = 15, ["sixteen"] = 16, ["seventeen"] = 17, ["eighteen"] = 18, ["nineteen"] = 19, ["twenty"] = 20,
    };

    // Cada idioma, con la clave con la que se compara: «English» e «inglés» son el mismo.
    internal static readonly Dictionary<string, string> ClavesIdioma = new(StringComparer.Ordinal)
    {
        ["ingles"] = "ingles", ["english"] = "ingles", ["frances"] = "frances", ["french"] = "frances",
        ["aleman"] = "aleman", ["german"] = "aleman", ["italiano"] = "italiano", ["italian"] = "italiano",
        ["portugues"] = "portugues", ["portuguese"] = "portugues", ["catalan"] = "catalan", ["valenciano"] = "valenciano",
        ["euskera"] = "euskera", ["gallego"] = "gallego", ["neerlandes"] = "neerlandes", ["holandes"] = "neerlandes",
        ["dutch"] = "neerlandes", ["chino"] = "chino", ["chinese"] = "chino", ["mandarin"] = "chino",
        ["japones"] = "japones", ["japanese"] = "japones", ["arabe"] = "arabe", ["arabic"] = "arabe", ["ruso"] = "ruso",
        ["russian"] = "ruso", ["polaco"] = "polaco", ["rumano"] = "rumano",
    };

    private const string NoPegado = @"(?<![\p{L}\p{Nd}])";
    private const string NoSigue = @"(?![\p{L}\p{Nd}])";
    private const string Del1Al9 = "un[oa]?|dos|tres|cuatro|cinco|seis|siete|ocho|nueve";
    // «once» y «ten» no están: sueltos, «once» en inglés es «una vez» y «ten» en español es «ten en cuenta». Con
    // unidad detrás («once años», «ten years») sí cuentan.
    private const string Desde10 =
        "diez|doce|trece|catorce|quince|dieciseis|diecisiete|dieciocho|diecinueve|veinte|veinti(" + Del1Al9 + ")" +
        @"|(treinta|cuarenta|cincuenta|sesenta|setenta|ochenta|noventa)(\s+y\s+(" + Del1Al9 + "))?|cien" +
        "|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty";
    private const string EnCifra = @"\p{Nd}+([.,]\p{Nd}+)*";

    // Todas trabajan sobre el texto plegado (minúsculas, sin tildes, la «ñ» se queda): véase Plegar.

    // Con una letra delante no es una cifra del CV, es parte de un nombre: «i18n», «x64», «a11y», «ES2022». Con la
    // letra detrás sí lo es: «10x», «200ms», «24h», «15personas».
    [GeneratedRegex(NoPegado + EnCifra, Opciones, TopeMs)]
    private static partial Regex Cifra();

    // «2.0», «3.1.4»: puede ser una versión («OAuth 2.0»); véase EsVersion.
    [GeneratedRegex(@"^[0-9](\.[0-9])+$", Opciones, TopeMs)]
    private static partial Regex Version();

    // Lo que, detrás de «2.5», dice que es una cantidad y no una versión: «2.5 veces», «9.5 sobre 10», «2.5x».
    [GeneratedRegex(@"\G\s*(veces|times|sobre|out\s+of|x)(?![\p{L}\p{Nd}])", Opciones, TopeMs)]
    private static partial Regex NoEsVersionDetras();

    // El punto o la coma de los millares («30.000»): seguido de tres dígitos justos.
    [GeneratedRegex(@"[.,](?=[0-9]{3}(?![0-9]))", Opciones, TopeMs)]
    private static partial Regex SeparadorMillares();

    // Un número, con cifra o con letra, y su unidad: «5 años», «5+ años», «cinco años», «5-year», «treinta y cinco
    // meses», «2 décadas», «5 %», «5k», «5 mil», «5 millones», «5 M».
    [GeneratedRegex(NoPegado + @"(?<!\p{Nd}[.,])(?<n>" + EnCifra + "|" + Desde10 + "|once|ten|" + Del1Al9 + "|one|two|three|four|five|six|seven|eight|nine)" +
        @"[\s\p{Pd}]*(\+\s*)?" +
        @"((?<anios>años?|years?|yrs?)|(?<meses>mes(es)?|months?)|(?<decadas>decadas?|decades?)|(?<porciento>%|por\s+ciento|percent)|(?<miles>k|mil)|(?<millones>millon(es)?)|(?<m>m))" +
        NoSigue, Opciones, TopeMs)]
    private static partial Regex Cantidad();

    [GeneratedRegex(NoPegado + "(" + Desde10 + ")" + NoSigue, Opciones, TopeMs)]
    private static partial Regex NumeroConLetra();

    // Los niveles que no se pueden añadir nunca: los del Marco Europeo («C1», «C-1», «C.1», «C 1», «C1+») y «bilingüe».
    // El nombre del grupo es la clave con la que se comparan.
    [GeneratedRegex(NoPegado + @"((?<mcer>[abc][\s.\p{Pd}]?[12])\+?|(?<bilingue>bilingues?|bilingual))" + NoSigue, Opciones, TopeMs)]
    private static partial Regex Nivel();

    // «Lengua materna» solo es un nivel si su párrafo habla de un idioma (en el de los idiomas, aunque el tramo no lo
    // nombre).
    [GeneratedRegex(NoPegado + "(?<nativo>materna)" + NoSigue, Opciones, TopeMs)]
    private static partial Regex NivelEnParrafoDeIdioma();

    private const string NombreIdioma =
        NoPegado + "(ingles|english|frances|french|aleman|german|italiano|italian|portugues|portuguese|catalan|valenciano|euskera|gallego" +
        "|neerlandes|holandes|dutch|chino|chinese|mandarin|japones|japanese|arabe|arabic|ruso|russian|polaco|rumano)" + NoSigue;

    [GeneratedRegex(NombreIdioma, Opciones, TopeMs)]
    internal static partial Regex Idioma();

    // Entre un idioma y su nivel con palabras corrientes solo puede haber, en la misma frase, hasta tres de estas:
    // «inglés: nivel alto», «nivel nativo de francés», «high level of English», «inglés hablado y escrito fluido». Si el nivel va delante, tampoco una
    // coma: «SQL avanzado, inglés B2» no es un nivel de inglés; «inglés, nivel profesional», sí.
    private const string Separacion = @"[^\w.;!?]+";
    private const string SeparacionSinComa = @"[^\w.;!?,]+";
    private const string PalabrasDeRelleno = "(nivel|level|de|del|of|en|in|con|with|muy|very|un|una|a|an|el|la|the|idioma|language" +
        "|casi|almost|tecnico|technical|hablado|escrito|spoken|written|oral|y|e|and)";
    private const string Relleno = "(" + Separacion + PalabrasDeRelleno + ")";
    private const string RellenoSinComa = "(" + SeparacionSinComa + PalabrasDeRelleno + ")";

    // Palabras corrientes que pueden ser un nivel de idioma. El nombre del grupo es la clave con la que se comparan.
    private const string PalabraDeNivel =
        NoPegado + "((?<nativo>nativ[oa]s?|native)|(?<fluido>fluid[oa]s?|fluidez|fluent(ly)?|fluency)|(?<avanzado>avanzad[oa]s?|advanced)" +
        "|(?<proficiency>proficiency|proficient)|(?<alto>alt[oa]|high)|(?<upper>upper)|(?<medio>medi[oa])|(?<intermedio>intermedi[oa]|intermediate)" +
        "|(?<basico>basic[oa]?)|(?<profesional>profesional|professional)|(?<competente>competente)|(?<excelente>excelente|excellent)|(?<experto>expert[oa]?))" + NoSigue;

    // Solo son un nivel junto al nombre de un idioma («inglés avanzado», «fluent English»): «cloud native»,
    // «comunicación fluida», «inglés B2 y experiencia profesional» o «inglés B2; SQL avanzado» no lo son.
    [GeneratedRegex(PalabraDeNivel +
        "((?<=" + NombreIdioma + Relleno + "{0,3}" + Separacion + @"\w+)|(?=" + RellenoSinComa + "{0,3}" + SeparacionSinComa + NombreIdioma + "))",
        Opciones, TopeMs)]
    private static partial Regex NivelJuntoAIdioma();

    // O en un tramo de tres palabras como mucho del párrafo de los idiomas que no nombra ninguno: «Inglés:» fijo y
    // «avanzado» en el tramo de al lado.
    [GeneratedRegex(PalabraDeNivel, Opciones, TopeMs)]
    private static partial Regex NivelSuelto();

    [GeneratedRegex(@"\w+", Opciones, TopeMs)]
    internal static partial Regex Palabra();

    // «http://», «https://», «ftp://» (también pegados a una letra, o con barras invertidas: «https:\\») o «www.», aunque
    // lleven espacios en medio («h t t p s : / /», «www . ejemplo»), y lo que les sigue. «HTTP:» sin las barras es el
    // protocolo, no una dirección.
    [GeneratedRegex(@"(?<marca>(h\s*t\s*t\s*p\s*s?|f\s*t\s*p\s*s?)\s*:\s*[/\\]\s*[/\\]|(?<![\p{L}\p{Nd}])w\s*w\s*w\s*\.)(?<resto>\S*)", Opciones, TopeMs)]
    private static partial Regex DireccionWeb();

    // Dominios de primer nivel corrientes.
    private static readonly HashSet<string> DominiosCorrientes = new(StringComparer.Ordinal)
    {
        "com", "net", "org", "io", "co", "es", "eu", "dev", "app", "me", "ly", "info", "biz", "ai", "cat", "xyz", "gl", "gg", "tv",
        "to", "us", "uk", "de", "fr", "it", "pt", "site", "online", "tech", "link",
    };

    // Con un espacio a un solo lado del punto («evil. com/x», «evil .com/x») solo se mira con uno de estos, porque si no
    // «…en APIs. Front/back» sería una dirección. Fuera los corrientes que también son palabras de un CV o idiomas
    // («Docker. Dev/Prod», «Remoto. Online/presencial», «Python. AI/ML», «Idiomas. ES/EN»). Con el espacio solo delante,
    // «net» tampoco: «Angular y .NET/C#» no es la dirección «y.net/c#».
    private const string DominiosConEspacio = "com|net|org|io|co|ly|biz|xyz|gg";

    // Sin «http» ni «www.»: un nombre con un dominio de primer nivel de 2 a 24 letras y una barra detrás («ejemplo.com/demo»,
    // «bit.ly/x», «evil.io\x»), con espacios alrededor del punto o de la barra («evil . com / x»). Sin la barra no se
    // mira: «ASP.NET», «Node.js» y «vue.es» se parecen demasiado. Con barra, lo que es una tecnología («ASP.NET/Core»,
    // «Node.js/Express») se deja fuera en EsTecnologia; «CI/CD», «TCP/IP» y «C#/.NET» no casan porque no tienen un nombre
    // con punto delante de la barra.
    [GeneratedRegex(@"(?<![\p{L}\p{Nd}@.\-])(?<nombre>[a-z0-9\-]+(\.[a-z0-9\-]+)*(\.|\s+\.\s+|\s+\.(?!net)(?=(" + DominiosConEspacio + @")\s*[/\\])|\.\s+(?=(" + DominiosConEspacio + @")\s*[/\\]))(?<tld>[a-z]{2,24}))\s*[/\\]\s*\S*",
        Opciones, TopeMs)]
    private static partial Regex DominioConRuta();

    // Nombres de tecnologías que parecen un dominio: «.js» no es ningún dominio de primer nivel y estos llevan uno que sí
    // lo es. Uno de ellos con barra detrás («ASP.NET/Core») no es una dirección web, esté o no en el CV de partida.
    private static readonly HashSet<string> Tecnologias = new(StringComparer.Ordinal)
    {
        "asp.net", "ado.net", "vb.net", "ml.net", "socket.io",
    };

    // Los espacios de nombres de .NET («System.Text.Json», «Microsoft.Extensions.Logging», «System.IO») también son
    // tecnologías: empiezan por «system» o «microsoft», el segundo trozo es uno de estos y, si hay más, no acaban en un
    // dominio corriente. «microsoft.evil.top/x», «System.Evil.Zip/x», «system.ru/x» y «microsoft.net.com/x» sí son direcciones.
    private static readonly HashSet<string> RaicesDeEspaciosDeNombres = new(StringComparer.Ordinal) { "system", "microsoft" };

    private static readonly HashSet<string> EspaciosDeNombres = new(StringComparer.Ordinal)
    {
        "text", "net", "io", "linq", "collections", "threading", "data", "extensions", "aspnetcore", "entityframeworkcore",
        "identity", "azure", "runtime", "security", "diagnostics", "componentmodel", "reflection", "xml", "web", "windows",
        "buffers", "memory", "globalization", "numerics", "configuration", "codeanalysis", "servicemodel", "visualstudio",
        "maui", "ml", "build", "graph", "resources", "drawing", "transactions",
    };

    [GeneratedRegex(@"^((https?|ftps?)://)?(www\.)?", Opciones, TopeMs)]
    private static partial Regex PrefijoWeb();

    [GeneratedRegex(@"[^\s@]+@[^\s@]+\.[^\s@]+", Opciones, TopeMs)]
    private static partial Regex Correo();

    // Nueve cifras o más, juntas o separadas por espacios, puntos, guiones o paréntesis, con o sin «+34» (como en ReglasTramo).
    [GeneratedRegex(@"(?<![\p{L}\p{N}])\+?\d(?:[ .\-()]{0,2}\d){8,}(?!\p{L})", Opciones, TopeMs)]
    private static partial Regex Telefono();

    /// <summary>
    /// Los datos de <paramref name="texto"/> que no están en ninguna de las <paramref name="fuentes"/>: cifras (de dos
    /// dígitos o más), cantidades con su unidad («5 años», «30 %»), números con letra desde «diez», idiomas y niveles de
    /// idioma, direcciones web, correos, teléfonos y los nombres de <paramref name="otrasEmpresas"/> (las de la app) que no
    /// salen en las fuentes. Se compara como en las <see cref="ReglasCandidatura"/>, línea a línea (una línea es un párrafo:
    /// «materna» o «avanzado» solo son un nivel en una línea que nombra un idioma). Sin repetir y en el orden en que salen;
    /// vacío si no hay ninguno. Si el texto no se puede comprobar a tiempo, uno de <see cref="TipoHechoNuevo.SinComprobar"/>.
    /// </summary>
    public static IReadOnlyList<HechoNuevo> Nuevos(string? texto, IEnumerable<string?> fuentes, IEnumerable<string?> otrasEmpresas)
    {
        ArgumentNullException.ThrowIfNull(fuentes);
        ArgumentNullException.ThrowIfNull(otrasEmpresas);
        var nuevos = new List<HechoNuevo>();
        void Apuntar(TipoHechoNuevo tipo, string cita, string motivo)
        {
            var nuevo = new HechoNuevo(tipo, cita, motivo);
            if (!nuevos.Contains(nuevo)) nuevos.Add(nuevo);
        }

        try
        {
            var lasFuentes = fuentes.ToList();
            var deFuentes = lasFuentes.SelectMany(Lineas).Select(Texto.De).ToList();
            var partida = new Hechos();
            foreach (var linea in deFuentes) partida.Anadir(linea, Idioma().IsMatch(linea.Plegado));
            var telefonos = deFuentes.SelectMany(Telefonos).Select(t => t.Clave).ToHashSet(StringComparer.Ordinal);
            var otras = FormasDeOtras(otrasEmpresas, "", "", Texto.De(string.Join((char)10, lasFuentes)).Plegado);

            foreach (var linea in Lineas(texto).Select(Texto.De))
            {
                // Las cifras de un teléfono son cosa del teléfono.
                var deTelefono = Telefonos(linea).ToList();
                foreach (var telefono in deTelefono.Where(t => !telefonos.Contains(t.Clave)))
                    Apuntar(TipoHechoNuevo.Telefono, linea.Cita(telefono), "Hay un teléfono que no está en tus datos.");
                foreach (var (tipo, hallazgo) in NuevosEn(linea, Idioma().IsMatch(linea.Plegado), partida))
                    if (!deTelefono.Any(t => t.Indice < hallazgo.Indice + hallazgo.Largo && hallazgo.Indice < t.Indice + t.Largo))
                        Apuntar(tipo, linea.Cita(hallazgo), Motivo(tipo, linea.Cita(hallazgo)));
                foreach (var otra in otras)
                    if (otra.Indice(linea) is >= 0 and var donde)
                        Apuntar(TipoHechoNuevo.OtraEmpresa, linea.Limpio.Substring(donde, otra.Plegado.Length).Trim(),
                            "Nombra una empresa que no está en tus datos.");
            }
        }
        catch (RegexMatchTimeoutException)
        {
            Apuntar(TipoHechoNuevo.SinComprobar, "", "El texto no se ha podido comprobar a tiempo.");
        }
        return nuevos;
    }

    private static string Motivo(TipoHechoNuevo tipo, string cita) => tipo switch
    {
        TipoHechoNuevo.Cifra => $"La cifra «{cita}» no está en tus datos.",
        TipoHechoNuevo.Cantidad => $"La cantidad «{cita}» no está en tus datos.",
        TipoHechoNuevo.Numero => $"El número «{cita}» no está en tus datos.",
        TipoHechoNuevo.Idioma => $"El idioma «{cita}» no está en tus datos.",
        TipoHechoNuevo.Nivel => $"El nivel de idioma «{cita}» no está en tus datos.",
        TipoHechoNuevo.DireccionWeb => "Hay una dirección web que no está en tus datos.",
        _ => "Hay un correo que no está en tus datos."
    };

    // Las líneas de un texto: cada una es un párrafo.
    private static string[] Lineas(string? texto) => (texto ?? "").Split(['\r', '\n', '\u2028', '\u2029'], StringSplitOptions.RemoveEmptyEntries);

    // La clave de un teléfono son sus nueve últimas cifras: sin separadores ni el prefijo +34, así que el mismo número escrito de otra forma es el mismo teléfono.
    private static IEnumerable<Hallazgo> Telefonos(Texto texto) =>
        from Match m in Telefono().Matches(texto.Plegado)
        let cifras = string.Concat(Ascii(m.Value).Where(char.IsAsciiDigit))
        select new Hallazgo(cifras[^9..], m.Index, m.Length);

    /// <summary>
    /// Las cifras, cantidades, números con letra, idiomas, niveles, direcciones web y correos de <paramref name="texto"/> que
    /// no están en <paramref name="partida"/>, en este orden. Una cantidad cuya cifra ya ha salido no sale dos veces; y un
    /// número con letra que va dentro de una cantidad («quince años») es cosa de la cantidad.
    /// </summary>
    /// <param name="conIdioma">Su párrafo habla de un idioma: «materna» o un nivel suelto («avanzado») cuentan como nivel.</param>
    internal static IEnumerable<(TipoHechoNuevo Tipo, Hallazgo Hallazgo)> NuevosEn(Texto texto, bool conIdioma, Hechos partida)
    {
        var cifrasNuevas = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cifra in Cifras(texto).Where(c => !partida.Cifras.Contains(c.Clave)))
        {
            cifrasNuevas.Add(cifra.Clave);
            yield return (TipoHechoNuevo.Cifra, cifra);
        }

        var cantidades = Cantidades(texto).ToList();
        foreach (var cantidad in cantidades.Where(c => !partida.Cantidades.Contains(c.Clave) && !cifrasNuevas.Contains(c.Clave.Split(' ')[0])))
            yield return (TipoHechoNuevo.Cantidad, cantidad);
        foreach (var numero in NumerosConLetra(texto).Where(n => !partida.Cifras.Contains(n.Clave) && !cantidades.Any(c => c.Indice <= n.Indice && n.Indice < c.Indice + c.Largo)))
            yield return (TipoHechoNuevo.Numero, numero);

        foreach (var idioma in Idiomas(texto).Where(i => !partida.Idiomas.Contains(i.Clave)))
            yield return (TipoHechoNuevo.Idioma, idioma);
        foreach (var nivel in Niveles(texto, conIdioma).Where(n => !partida.Niveles.Contains(n.Clave)))
            yield return (TipoHechoNuevo.Nivel, nivel);

        foreach (var web in DireccionesWeb(texto).Where(w => w.Clave.Length == 0 || !partida.DireccionesWeb.Contains(w.Clave)))
            yield return (TipoHechoNuevo.DireccionWeb, web);
        foreach (var correo in Correos(texto).Where(c => !partida.Correos.Contains(c.Clave)))
            yield return (TipoHechoNuevo.Correo, correo);
    }

    /// <summary>Un texto sin invisibles y en NFKC, y el mismo plegado para buscar en él (miden lo mismo).</summary>
    internal readonly record struct Texto(string Limpio, string Plegado)
    {
        public static Texto De(string? texto)
        {
            var limpio = Limpiar(texto);
            return new Texto(limpio, Plegar(limpio));
        }

        /// <summary>El trozo del texto limpio donde está <paramref name="hallazgo"/>, sin espacios a los lados.</summary>
        public string Cita(Hallazgo hallazgo) => Limpio.Substring(hallazgo.Indice, hallazgo.Largo).Trim();
    }

    /// <summary>Un dato encontrado en un texto: la clave con la que se compara y dónde está.</summary>
    internal readonly record struct Hallazgo(string Clave, int Indice, int Largo);

    /// <summary>Lo que ya dicen las fuentes.</summary>
    internal sealed class Hechos
    {
        public HashSet<string> Cifras { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Cantidades { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Idiomas { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Niveles { get; } = new(StringComparer.Ordinal);
        public HashSet<string> DireccionesWeb { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Correos { get; } = new(StringComparer.Ordinal);

        /// <summary>Lo que dice <paramref name="texto"/>; <paramref name="conIdioma"/> si su párrafo habla de un idioma.</summary>
        public void Anadir(Texto texto, bool conIdioma)
        {
            Cifras.UnionWith(ReglasHechos.Cifras(texto).Concat(NumerosConLetra(texto)).Select(h => h.Clave));
            Cantidades.UnionWith(ReglasHechos.Cantidades(texto).Select(h => h.Clave));
            Idiomas.UnionWith(ReglasHechos.Idiomas(texto).Select(h => h.Clave));
            Niveles.UnionWith(ReglasHechos.Niveles(texto, conIdioma).Select(h => h.Clave));
            DireccionesWeb.UnionWith(ReglasHechos.DireccionesWeb(texto).Select(h => h.Clave).Where(c => c.Length > 0));
            Correos.UnionWith(ReglasHechos.Correos(texto).Select(h => h.Clave));
        }
    }

    // Cifras de dos o más dígitos. «30.000», «30,000» y «30000» son la misma; «3,5» y «3.5», también.
    internal static IEnumerable<Hallazgo> Cifras(Texto texto) =>
        from Match m in Cifra().Matches(texto.Plegado)
        let cifra = Ascii(m.Value)
        where cifra.Count(char.IsAsciiDigit) >= 2 && !EsVersion(texto, m, cifra)
        select new Hallazgo(ClaveCifra(cifra), m.Index, m.Length);

    // «OAuth 2.0», «TLS 1.3», «.NET 6.0»: una versión va detrás del nombre de una tecnología, que se reconoce por llevar
    // alguna mayúscula. «Nota de 9.5 sobre 9», «Rendimiento 2.5 veces mayor» y «python 3.8» (en minúsculas) cuentan
    // como cifras.
    private static bool EsVersion(Texto texto, Match cifra, string enAscii)
    {
        if (!Version().IsMatch(enAscii) || NoEsVersionDetras().IsMatch(texto.Plegado, cifra.Index + cifra.Length)) return false;
        var antes = texto.Limpio.AsSpan(0, cifra.Index).TrimEnd();
        var inicio = antes.Length;
        while (inicio > 0 && !char.IsWhiteSpace(antes[inicio - 1]) && antes[inicio - 1] is not ('(' or ',' or ';' or ':')) inicio--;
        foreach (var c in antes[inicio..])
            if (char.IsUpper(c)) return true;
        return false;
    }

    private static string ClaveCifra(string enAscii) => SeparadorMillares().Replace(enAscii, "").Replace('.', ',');

    // «5 años», «5+ años», «5-year» y «cinco años» son la misma cantidad: «5 años». «5k» y «5 mil», también.
    internal static IEnumerable<Hallazgo> Cantidades(Texto texto)
    {
        foreach (Match m in Cantidad().Matches(texto.Plegado))
        {
            var n = m.Groups["n"].Value;
            var conCifra = char.IsDigit(n[0]);
            // «k» y «M» solo detrás de una cifra, y «M» en mayúscula: «5 m» son metros.
            if (m.Groups["m"].Success && (!conCifra || texto.Limpio[m.Groups["m"].Index] != 'M')) continue;
            if (m.Groups["miles"].Value == "k" && !conCifra) continue;
            var unidad = m.Groups["anios"].Success ? "años" : m.Groups["meses"].Success ? "meses" : m.Groups["decadas"].Success ? "decadas"
                : m.Groups["porciento"].Success ? "%" : m.Groups["miles"].Success ? "k" : "M";
            var numero = conCifra ? ClaveCifra(Ascii(n)) : Valor(n).ToString(CultureInfo.InvariantCulture);
            if (numero.All(char.IsAsciiDigit)) numero = numero.TrimStart('0') is { Length: > 0 } sinCeros ? sinCeros : "0";
            yield return new Hallazgo($"{numero} {unidad}", m.Index, m.Length);
        }
    }

    // Los números con letra desde «diez»: valen lo que su cifra («quince» es «15»).
    internal static IEnumerable<Hallazgo> NumerosConLetra(Texto texto) =>
        from Match m in NumeroConLetra().Matches(texto.Plegado)
        select new Hallazgo(Valor(m.Value).ToString(CultureInfo.InvariantCulture), m.Index, m.Length);

    // «quince», «veintidos», «treinta y cinco», «twelve».
    private static int Valor(string conLetra)
    {
        if (Numeros.TryGetValue(conLetra, out var valor)) return valor;
        if (conLetra.StartsWith("veinti", StringComparison.Ordinal)) return 20 + Numeros[conLetra[6..]];
        var partes = conLetra.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return Numeros[partes[0]] + Numeros[partes[^1]];
    }

    internal static IEnumerable<Hallazgo> Idiomas(Texto texto) =>
        from Match m in Idioma().Matches(texto.Plegado)
        select new Hallazgo(ClavesIdioma[m.Value], m.Index, m.Length);

    internal static IEnumerable<Hallazgo> Niveles(Texto texto, bool conIdioma)
    {
        foreach (var nivel in ConClaveDeGrupo(Nivel(), texto.Plegado))
        {
            if (nivel.Clave == "bilingue") { yield return nivel; continue; }
            // Con un espacio en medio solo es un nivel si la letra es una «B» o una «C»: «C 1» y «c 1» sí; «pasé de 4 a 2»
            // y «A 2-year role», no.
            if (char.IsWhiteSpace(texto.Plegado[nivel.Indice + 1]) && texto.Plegado[nivel.Indice] is not ('b' or 'c')) continue;
            yield return nivel with { Clave = $"{nivel.Clave[0]}{nivel.Clave[^1]}" };
        }
        var suelto = conIdioma && !Idioma().IsMatch(texto.Plegado) && Palabra().Count(texto.Plegado) <= 3;
        foreach (var nivel in ConClaveDeGrupo(suelto ? NivelSuelto() : NivelJuntoAIdioma(), texto.Plegado)) yield return nivel;
        if (!conIdioma) yield break;
        foreach (var nivel in ConClaveDeGrupo(NivelEnParrafoDeIdioma(), texto.Plegado)) yield return nivel;
    }

    // La clave es el nombre del grupo que ha casado; en el Marco Europeo, lo casado («c-1»), que quien llama arregla.
    private static IEnumerable<Hallazgo> ConClaveDeGrupo(Regex regla, string plegado)
    {
        var grupos = regla.GetGroupNames().Where(g => g != "0").ToArray();
        foreach (Match m in regla.Matches(plegado))
        {
            var grupo = grupos.First(g => m.Groups[g].Success);
            yield return new Hallazgo(grupo == "mcer" ? m.Groups[grupo].Value : grupo, m.Index, m.Length);
        }
    }

    // La clave es la dirección sin «http(s)://», sin «www.» y sin la puntuación del final. Queda vacía, y entonces
    // nunca vale, si la marca va con espacios en medio («h t t p s://», «www . ejemplo . com»).
    internal static IEnumerable<Hallazgo> DireccionesWeb(Texto texto)
    {
        var conMarca = DireccionWeb().Matches(texto.Plegado).ToList();
        foreach (var m in conMarca)
            yield return new Hallazgo(m.Groups["marca"].Value.Any(char.IsWhiteSpace) ? "" : ClaveWeb(m.Value), m.Index, m.Length);
        // Lo que ya es parte de una dirección con marca («https://ejemplo.com/demo») no se apunta otra vez.
        foreach (Match m in DominioConRuta().Matches(texto.Plegado))
            if (!conMarca.Any(c => c.Index <= m.Index && m.Index < c.Index + c.Length) && !EsTecnologia(m))
                yield return new Hallazgo(ClaveWeb(m.Value), m.Index, m.Length);
    }

    private static bool EsTecnologia(Match dominio)
    {
        var nombre = SinEspacios(dominio.Groups["nombre"].Value);
        var tld = dominio.Groups["tld"].Value;
        return tld == "js" || Tecnologias.Contains(nombre) || EsEspacioDeNombres(nombre.Split('.'), tld);
    }

    private static bool EsEspacioDeNombres(string[] trozos, string tld) =>
        trozos.Length >= 2 && RaicesDeEspaciosDeNombres.Contains(trozos[0]) && EspaciosDeNombres.Contains(trozos[1])
        && (trozos.Length == 2 || !DominiosCorrientes.Contains(tld));

    // Sin espacios y con las barras invertidas como barras: «evil . com \ x» y «evil.com/x» son la misma dirección.
    private static string ClaveWeb(string direccion) =>
        PrefijoWeb().Replace(SinEspacios(direccion).Replace('\\', '/'), "").TrimEnd('.', ',', ';', ':', ')', '/');

    private static string SinEspacios(string texto) => string.Concat(texto.Where(c => !char.IsWhiteSpace(c)));

    internal static IEnumerable<Hallazgo> Correos(Texto texto) =>
        from Match m in Correo().Matches(texto.Plegado)
        select new Hallazgo(m.Value.Trim('.', ',', ';', ':', '(', ')', '<', '>'), m.Index, m.Length);

    /// <summary>
    /// Una forma del nombre de una empresa, plegada, y si es de una sola palabra, cómo se escribe: entonces solo cuenta con
    /// sus mayúsculas («Meta» o «META», no «mi meta es…»); y si solo lleva la inicial en mayúscula, tampoco a principio de
    /// frase, donde cualquier palabra la lleva («Atento a los detalles», no; «Trabajé en Atento», sí).
    /// </summary>
    internal sealed record FormaDeNombre(string Plegado, string? Escrita)
    {
        // Dónde está en el texto (véase IndiceDePalabra); -1 si no está.
        public int Indice(Texto texto) =>
            IndicesDePalabra(texto.Plegado, Plegado).FirstOrDefault(i => Escrita is null || Cuenta(texto.Limpio, i), -1);

        private bool Cuenta(string limpio, int indice)
        {
            var encontrada = limpio.AsSpan(indice, Plegado.Length);
            var todasMayusculas = true;
            var comoSeEscribe = true;
            for (var i = 0; i < encontrada.Length; i++)
            {
                if (char.IsLower(encontrada[i])) todasMayusculas = false;
                if (char.IsUpper(encontrada[i]) != char.IsUpper(Escrita![i])) comoSeEscribe = false;
            }
            if (todasMayusculas) return true;
            return comoSeEscribe && !(SoloLaInicial(Escrita!) && APrincipioDeFrase(limpio, indice));
        }

        private static bool SoloLaInicial(string escrita) => char.IsUpper(escrita[0]) && !escrita.Skip(1).Any(char.IsUpper);

        // Al principio del texto o de una línea, o detrás de «. », «! » o «? ».
        private static bool APrincipioDeFrase(string limpio, int indice)
        {
            var antes = indice;
            while (antes > 0 && limpio[antes - 1] is ' ' or '\t' or (char)0xA0) antes--;
            if (antes == 0) return true;
            var signo = limpio[antes - 1];
            return Saltos(signo.ToString()) > 0 || (antes < indice && signo is '.' or '!' or '?');
        }
    }

    /// <summary>
    /// Las formas (enteras y sin espacios, ya plegadas) de los nombres de <paramref name="otrasEmpresas"/> que cuentan como
    /// otra empresa en un texto. Fuera los de 1 o 2 letras, los que solo llevan palabras corrientes, los que son
    /// <paramref name="destino"/> o <paramref name="partida"/> (ya normalizados), los que forman parte de
    /// <paramref name="destino"/> y los que ya están en <paramref name="yaEstan"/> (plegado).
    /// </summary>
    internal static IReadOnlyList<FormaDeNombre> FormasDeOtras(IEnumerable<string?> otrasEmpresas, string destino, string partida, string yaEstan) =>
        otrasEmpresas
            .Select(n => (Original: Limpiar(n), Normalizado: NombresEmpresa.Normalizar(SinSueltos(n ?? ""))))
            .Where(n => n.Normalizado != destino && n.Normalizado != partida
                && !n.Normalizado.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(p => PalabrasGenericas.Contains(p) || PalabrasCorrientes.Contains(p)))
            .SelectMany(n => new[] { n.Normalizado, n.Normalizado.Replace(" ", "", StringComparison.Ordinal) }.Select(forma => new FormaDeNombre(forma,
                n.Normalizado.Contains(' ', StringComparison.Ordinal) ? null : PalabraEscrita(n.Original, n.Normalizado))))
            .Where(n => n.Plegado.Count(char.IsLetterOrDigit) > 2 && IndiceDePalabra(destino, n.Plegado) < 0 && IndiceDePalabra(yaEstan, n.Plegado) < 0)
            .DistinctBy(n => n.Plegado, StringComparer.Ordinal)
            .ToList();

    // La palabra de «original» que, plegada, es «plegada» («Meta» en «Meta Platforms, Inc.» si es «meta»); null si no hay.
    private static string? PalabraEscrita(string original, string plegada) =>
        Palabra().Matches(original).Select(m => m.Value).FirstOrDefault(p => Plegar(p) == plegada);

    // Dónde está «palabra» en el texto sin ser parte de otra más larga; -1 si no está.
    internal static int IndiceDePalabra(string plegado, string palabra) => IndicesDePalabra(plegado, palabra).FirstOrDefault(-1);

    // Todos los sitios donde está «palabra» en el texto sin ser parte de otra más larga.
    private static IEnumerable<int> IndicesDePalabra(string plegado, string palabra)
    {
        for (var i = plegado.IndexOf(palabra, StringComparison.Ordinal); i >= 0; i = plegado.IndexOf(palabra, i + 1, StringComparison.Ordinal))
        {
            var fin = i + palabra.Length;
            if ((i == 0 || !char.IsLetterOrDigit(plegado[i - 1])) && (fin == plegado.Length || !char.IsLetterOrDigit(plegado[fin])))
                yield return i;
        }
    }

    // Saltos de línea de cualquier tipo; el par de retorno de carro y salto cuenta como uno.
    internal static int Saltos(string texto)
    {
        var saltos = 0;
        for (var i = 0; i < texto.Length; i++)
        {
            var c = texto[i];
            if (c == '\r' && i + 1 < texto.Length && texto[i + 1] == '\n') continue;
            if (c is '\n' or '\r' || char.GetUnicodeCategory(c) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) saltos++;
        }
        return saltos;
    }

    // Sin invisibles y en NFKC: los dígitos y las letras de ancho completo o en superíndice pasan a los corrientes.
    internal static string Limpiar(string? texto) => Textos.QuitarInvisibles(SinSueltos(texto ?? "")).Normalize(NormalizationForm.FormKC);

    // Medio par de sustitutos suelto o un código que no es de ningún carácter (los dos últimos del plano básico) pasan
    // a «?»: con ellos dentro, normalizar el texto lanza una excepción.
    internal static string SinSueltos(string texto)
    {
        StringBuilder? arreglado = null;
        for (var i = 0; i < texto.Length; i++)
        {
            var c = texto[i];
            if (char.IsHighSurrogate(c) && i + 1 < texto.Length && char.IsLowSurrogate(texto[i + 1])) { i++; continue; }
            if (char.IsSurrogate(c) || c >= 0xFFFE) (arreglado ??= new StringBuilder(texto))[i] = '?';
        }
        return arreglado?.ToString() ?? texto;
    }

    /// <summary>
    /// Minúsculas y sin tildes ni diéresis (la «ñ» se queda), carácter a carácter: el resultado mide lo mismo que
    /// <paramref name="limpio"/> (ya en NFKC), así que un índice suyo vale para citar el texto limpio.
    /// </summary>
    internal static string Plegar(string limpio) => string.Create(limpio.Length, limpio, static (destino, origen) =>
    {
        for (var i = 0; i < origen.Length; i++)
        {
            var c = char.ToLowerInvariant(origen[i]);
            if (c > 0x7F && c != 'ñ' && !char.IsSurrogate(c))
            {
                var suelto = c.ToString().Normalize(NormalizationForm.FormD);
                if (suelto.Length > 1 && CharUnicodeInfo.GetUnicodeCategory(suelto[1]) == UnicodeCategory.NonSpacingMark) c = suelto[0];
            }
            destino[i] = c;
        }
    });

    // Los dígitos de cualquier escritura, en los del 0 al 9.
    private static string Ascii(string cifra) =>
        string.Concat(cifra.Select(c => char.IsDigit(c) ? (char)('0' + CharUnicodeInfo.GetDecimalDigitValue(c)) : c));
}
