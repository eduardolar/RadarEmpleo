using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RadarEmpleo.Domain;

/// <summary>
/// Un fallo de una candidatura preparada, con los mismos campos que los del revisor (<c>documento</c>, <c>tramo</c>,
/// <c>cita</c>, <c>problema</c>, <c>arreglo</c>), porque los dos van a Claude en la corrección.
/// </summary>
/// <param name="Tramo">El tramo del fallo; null si es del documento entero (las páginas, la carta que no nombra la empresa).</param>
/// <param name="Cita">El trozo del texto propuesto que falla; vacío si no hay ninguno que citar.</param>
/// <param name="Corregible">false si Claude no lo puede arreglar cambiando tramos (está en un tramo fijo): no merece otra vuelta.</param>
public sealed record FalloCandidatura(TipoDocumento Documento, string? Tramo, string Cita, string Problema, string Arreglo,
    bool Corregible = true);

/// <summary>Lo que miran las <see cref="ReglasCandidatura"/>.</summary>
public sealed record DatosReglasCandidatura
{
    /// <summary>Todos los tramos del CV de partida, también los fijos: de ellos salen las cifras, niveles y direcciones que ya había.</summary>
    public required IReadOnlyList<Tramo> Cv { get; init; }
    public IReadOnlyList<CambioTramo> CambiosCv { get; init; } = [];
    /// <summary>Páginas del PDF del CV; null si todavía no se ha convertido.</summary>
    public int? PaginasCv { get; init; }
    /// <summary>Los tramos de la carta de partida; vacío si la candidatura no lleva carta.</summary>
    public IReadOnlyList<Tramo> Carta { get; init; } = [];
    public IReadOnlyList<CambioTramo> CambiosCarta { get; init; } = [];
    public int? PaginasCarta { get; init; }
    /// <summary>La empresa para la que se hizo el CV de partida; null si es el CV base.</summary>
    public string? EmpresaCvPartida { get; init; }
    /// <summary>
    /// La empresa de esta candidatura: si es la misma que la del CV de partida, su nombre no es un resto; y las cifras
    /// de su nombre («Estudio 54») se pueden escribir.
    /// </summary>
    public string? EmpresaDestino { get; init; }
    /// <summary>
    /// El texto del CV base: lo que del nombre de la empresa de partida esté también ahí se puede quedar en el CV (un
    /// trabajo anterior). En la carta no: una carta para otra empresa no nombra la de partida.
    /// </summary>
    public string? TextoCvBase { get; init; }
    /// <summary>
    /// Los nombres de las empresas de la app (las de las candidaturas), sin contar la de destino: en un tramo cambiado no
    /// pueden aparecer si no están ya en el CV de partida ni en <see cref="TextoCvBase"/> (serían un empleador inventado o
    /// una carta para otra empresa).
    /// </summary>
    public IReadOnlyList<string> OtrasEmpresas { get; init; } = [];
}

/// <summary>
/// Las reglas que Claude no puede saltarse al redactar un CV y una carta, sin BD, sin reloj y sin IA: se comprueban
/// sobre los tramos de partida y los cambios propuestos, y lo que falla vuelve a Claude para que lo corrija.
/// <para>
/// <b>Lo que no se puede cazar así</b> (queda para el revisor y para Eduardo): un dato inventado escrito con palabras
/// (una tecnología, un cargo, «un lustro», «más de dos años», «cinco largos años»), una cifra de un solo dígito sin
/// unidad detrás («equipo de 8 personas») o con una letra delante («v15»), un número con letra por debajo de diez sin
/// unidad, un nivel que ya tenía otro idioma («Francés C1» deja pasar «Inglés C1»), un nivel insinuado sin nombrarlo,
/// un nivel con palabras corrientes lejos del nombre del idioma («Inglés: B2. Nivel avanzado en reuniones»),
/// una dirección web sin «http», sin «www.» y sin ruta («ejemplo.com», «ejemplo punto com»), una con un espacio a un solo
/// lado del punto y un dominio que parece una palabra («ejemplo. dev/x», «ejemplo .net/x») y la empresa de partida
/// escrita de otra manera.
/// </para>
/// </summary>
public static partial class ReglasCandidatura
{
    /// <summary>Largo máximo del texto de un tramo del CV (el del esquema de Redactar).</summary>
    public const int LargoMaximoCv = 600;
    /// <summary>Largo máximo del texto de un tramo de la carta.</summary>
    public const int LargoMaximoCarta = 1200;
    /// <summary>Largo máximo de la cita, el problema y el arreglo de un fallo (el del esquema de Revisar).</summary>
    public const int LargoMaximoCampo = 300;

    // Tope de cada búsqueda: ninguna debería acercarse, pero un texto retorcido no puede dejar colgada la preparación.
    private const int TopeMs = 2000;
    private const RegexOptions Opciones = RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;

    private const string ConLetra = "No la escribas tampoco con letra.";

    // Palabras del nombre de una empresa que no la distinguen: por sí solas no son un resto.
    private static readonly HashSet<string> PalabrasGenericas = new(StringComparer.Ordinal)
    {
        "grupo", "group", "sistemas", "systems", "software", "soluciones", "solutions", "servicios", "services",
        "consulting", "consultoria", "consultores", "tecnologia", "tecnologias", "technology", "technologies", "tech",
        "digital", "data", "labs", "global", "internacional", "international", "españa", "spain", "iberia", "europe",
        "europa", "banco", "bank", "seguros", "ingenieria", "informatica", "desarrollo", "para", "with", "empresa", "empresas",
        "company", "companies", "compañia", "compania", "corp", "corporation", "corporacion", "sociedad", "inc", "ltd",
    };

    // Palabras corrientes (y de tecnologías) que pueden ser el nombre de una empresa: un nombre hecho solo de estas y de
    // las genéricas no se busca como otra empresa, porque saldría en cualquier CV.
    private static readonly HashSet<string> PalabrasCorrientes = new(StringComparer.Ordinal)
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
    private static readonly Dictionary<string, string> ClavesIdioma = new(StringComparer.Ordinal)
    {
        ["ingles"] = "ingles", ["english"] = "ingles", ["frances"] = "frances", ["french"] = "frances",
        ["aleman"] = "aleman", ["german"] = "aleman", ["italiano"] = "italiano", ["italian"] = "italiano",
        ["portugues"] = "portugues", ["portuguese"] = "portugues", ["catalan"] = "catalan", ["valenciano"] = "valenciano",
        ["euskera"] = "euskera", ["gallego"] = "gallego", ["neerlandes"] = "neerlandes", ["holandes"] = "neerlandes",
        ["dutch"] = "neerlandes", ["chino"] = "chino", ["chinese"] = "chino", ["mandarin"] = "chino",
        ["japones"] = "japones", ["japanese"] = "japones", ["arabe"] = "arabe", ["arabic"] = "arabe", ["ruso"] = "ruso",
        ["russian"] = "ruso", ["polaco"] = "polaco", ["rumano"] = "rumano",
    };

    // El español, que no está en ClavesIdioma: tampoco nombra por sí solo una empresa («Banco Español de Crédito»).
    private static readonly HashSet<string> OtrosIdiomas = new(StringComparer.Ordinal) { "español", "espanol", "castellano", "spanish" };

    // Palabras de enlace de un nombre, que no cuentan para sus iniciales: «Caja de Ahorros del Mediterráneo» es «CAM».
    private static readonly HashSet<string> PalabrasDeEnlace = new(StringComparer.Ordinal)
    {
        "el", "la", "los", "las", "de", "del", "y", "e", "the", "and", "of", "for",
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
    private static partial Regex Idioma();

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
    private static partial Regex Palabra();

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

    /// <summary>
    /// Los fallos de la propuesta, primero los del CV y luego los de la carta; vacío si no hay ninguno. De un cambio a
    /// un tramo que no existe o que es fijo, o que pasa del largo máximo, solo se dice eso.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Unas páginas menores que 1.</exception>
    public static IReadOnlyList<FalloCandidatura> Comprobar(DatosReglasCandidatura datos)
    {
        ArgumentNullException.ThrowIfNull(datos);
        var fallos = new List<FalloCandidatura>();
        // Un trabajo anterior puede salir en el CV, pero la carta es para esta empresa: ahí el nombre de la otra siempre sobra.
        var restosCv = RestosEmpresa(datos, datos.TextoCvBase);
        var restosCarta = RestosEmpresa(datos, null);
        var otras = NombresDeOtras(datos);
        // La carta tiene que nombrar la empresa a la que se dirige.
        var destino = NombresEmpresa.Normalizar(SinSueltos(datos.EmpresaDestino ?? ""));
        var formasDestino = destino.Length == 0 ? null : FormasDelDestino(destino);

        // En el CV solo vale lo que ya decía el CV de partida; en la carta, además, lo que ya decía la carta de partida.
        // Las cifras del nombre de la empresa a la que se escribe valen en los dos. Se sacan dentro del tope de tiempo de
        // cada documento.
        Hechos delCv() => Hechos.De(datos.EmpresaDestino, datos.Cv);
        Hechos deLosDos() => Hechos.De(datos.EmpresaDestino, datos.Cv, datos.Carta);
        ComprobarDocumento(TipoDocumento.CV, datos.Cv, datos.CambiosCv, datos.PaginasCv, LargoMaximoCv, delCv, restosCv, otras, null, null, fallos);
        ComprobarDocumento(TipoDocumento.Carta, datos.Carta, datos.CambiosCarta, datos.PaginasCarta, LargoMaximoCarta, deLosDos, restosCarta, otras,
            datos.EmpresaDestino?.Trim(), datos.Carta.Count > 0 ? formasDestino : null, fallos);
        return fallos;
    }

    /// <param name="otras">Los nombres de otras empresas que no pueden salir en un tramo cambiado (<see cref="NombresDeOtras"/>).</param>
    /// <param name="formasDestino">Si no es null, el documento como va a quedar tiene que llevar alguna (la carta nombra la
    /// empresa <paramref name="destino"/>).</param>
    private static void ComprobarDocumento(TipoDocumento documento, IReadOnlyList<Tramo> tramos, IReadOnlyList<CambioTramo> cambios,
        int? paginas, int largoMaximo, Func<Hechos> hechosDePartida, IReadOnlyList<string> restos, IReadOnlyList<FormaDeNombre> otras,
        string? destino, IReadOnlyList<FormaDeNombre>? formasDestino, List<FalloCandidatura> fallos)
    {
        void Apuntar(string? tramo, string cita, string problema, string arreglo, bool corregible)
        {
            var fallo = new FalloCandidatura(documento, tramo, Recortar(SinSueltos(cita).Trim()), Recortar(SinSueltos(problema)), Recortar(arreglo), corregible);
            if (!fallos.Contains(fallo)) fallos.Add(fallo);
        }

        if (paginas is { } cuantas)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(cuantas, 1, nameof(paginas));
            if (cuantas > 1)
                Apuntar(null, "", $"{(documento == TipoDocumento.CV ? "El CV" : "La carta")} ocupa {cuantas} páginas y tiene que caber en una.",
                    "Acorta los tramos que has cambiado hasta que quepa en una página.", true);
        }

        var porId = new Dictionary<string, Tramo>(StringComparer.Ordinal);
        foreach (var tramo in tramos) porId.TryAdd(tramo.Id, tramo);
        var nuevos = new Dictionary<string, string>(StringComparer.Ordinal);

        // Primero, lo que se ve sin leer el texto: si el cambio no se puede aplicar, su contenido no se mira.
        foreach (var cambio in cambios)
        {
            var texto = cambio.Texto ?? "";
            if (!porId.TryGetValue(cambio.Tramo ?? "", out var tramo))
            {
                Apuntar(cambio.Tramo, texto, $"El tramo «{cambio.Tramo}» no existe en este documento.",
                    "Usa solo los identificadores de tramo que se te han dado, tal como están escritos.", true);
                continue;
            }
            if (tramo.Fijo)
            {
                Apuntar(tramo.Id, texto, $"El tramo «{tramo.Id}» es fijo y no se puede cambiar.",
                    "Quita este cambio: los tramos fijos se quedan como están.", true);
                continue;
            }
            if (nuevos.ContainsKey(tramo.Id))
            {
                Apuntar(tramo.Id, texto, $"El tramo «{tramo.Id}» tiene más de un cambio.", "Deja un solo cambio por tramo.", true);
                continue;
            }
            if (texto.Length > largoMaximo)
            {
                Apuntar(tramo.Id, texto, $"El texto tiene {texto.Length} caracteres y el máximo de un tramo es {largoMaximo}.",
                    $"Acórtalo a {largoMaximo} caracteres como mucho.", true);
                continue;
            }
            if (SinSueltos(texto) != texto)
            {
                Apuntar(tramo.Id, texto, "El texto lleva un carácter no válido (medio emoji suelto o un código que no es de ningún carácter).",
                    "Escribe el texto solo con letras, cifras, espacios y signos de puntuación corrientes.", true);
                continue;
            }
            nuevos.Add(tramo.Id, texto);

            if (Textos.PrimerInvisible(texto) is { } invisible)
                Apuntar(tramo.Id, Textos.QuitarInvisibles(texto), $"El texto lleva un carácter que no se ve (U+{(int)invisible:X4}).",
                    "Escribe el texto solo con letras, cifras, espacios y signos de puntuación corrientes.", true);
            var saltos = Saltos(texto);
            if (saltos > Saltos(tramo.Nucleo))
                Apuntar(tramo.Id, texto, $"El texto lleva más saltos de línea ({saltos}) que el tramo de partida ({Saltos(tramo.Nucleo)}).",
                    "Escríbelo con los mismos saltos de línea que tenía el tramo, o con menos.", true);
        }

        // Luego, lo que dice el texto. «Lengua materna» solo es un nivel si su párrafo, como va a quedar, habla de un
        // idioma.
        var comoQueda = tramos
            .Select(t => nuevos.TryGetValue(t.Id, out var nuevo) ? (Tramo: t, Cambiado: true, Texto: Texto.De(nuevo)) : (Tramo: t, Cambiado: false, Texto: Texto.De(t.Nucleo)))
            .ToList();
        try
        {
            var partida = hechosDePartida();
            var conIdioma = comoQueda.Where(q => Idioma().IsMatch(q.Texto.Plegado)).Select(q => Parrafo(q.Tramo.Id)).ToHashSet(StringComparer.Ordinal);
            foreach (var (tramo, _, texto) in comoQueda.Where(q => q.Cambiado))
            {
                ComprobarHechos(tramo.Id, texto, conIdioma.Contains(Parrafo(tramo.Id)), partida, Apuntar);
                ComprobarDatosDelTramo(tramo, texto, conIdioma.Contains(Parrafo(tramo.Id)), partida, Apuntar);
            }
        }
        catch (RegexMatchTimeoutException)
        {
            Apuntar(null, "", "Los cambios no se han podido comprobar a tiempo.", "Escribe los textos más cortos y más sencillos.", true);
        }

        // Los restos de la empresa se miran en el documento como va a quedar: también en lo que Claude no ha tocado.
        foreach (var (tramo, cambiado, texto) in comoQueda)
        {
            foreach (var resto in restos)
            {
                var donde = IndiceDePalabra(texto.Plegado, resto);
                if (donde < 0) continue;
                Apuntar(tramo.Id, texto.Limpio.Substring(donde, resto.Length),
                    "Queda el nombre de la empresa para la que se hizo el documento de partida.",
                    tramo.Fijo ? "Está en un tramo fijo, que no puedes cambiar: hace falta otro documento de partida."
                        : cambiado ? "Quita ese nombre del texto." : "Reescribe este tramo sin ese nombre.",
                    !tramo.Fijo);
                break;
            }
        }

        // Otra empresa de las candidaturas en lo que ha escrito Claude: un empleador inventado o una carta para otra.
        foreach (var (tramo, _, texto) in comoQueda.Where(q => q.Cambiado))
        {
            foreach (var otra in otras)
            {
                var donde = otra.Indice(texto);
                if (donde < 0) continue;
                Apuntar(tramo.Id, texto.Limpio.Substring(donde, otra.Plegado.Length),
                    "Nombra otra empresa de las candidaturas, que no está en el CV de partida ni en la experiencia del perfil.",
                    "Quita ese nombre: solo valen las empresas en las que se ha trabajado y la de esta candidatura.", true);
                break;
            }
        }

        if (formasDestino is not null && !comoQueda.Any(q => formasDestino.Any(f => f.Indice(q.Texto) >= 0)))
            Apuntar(null, "", $"La carta no nombra a la empresa a la que va dirigida ({destino}).",
                $"Nombra a {destino} en alguno de los tramos que puedes cambiar.", true);
    }

    private static void ComprobarHechos(string tramo, Texto texto, bool conIdioma, Hechos partida, Action<string?, string, string, string, bool> apuntar)
    {
        string Cita(Hallazgo h) => texto.Limpio.Substring(h.Indice, h.Largo).Trim();
        void Apuntar(Hallazgo h, string problema, string arreglo) => apuntar(tramo, Cita(h), problema, arreglo, true);

        var cifrasNuevas = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cifra in Cifras(texto).Where(c => !partida.Cifras.Contains(c.Clave)))
        {
            cifrasNuevas.Add(cifra.Clave);
            Apuntar(cifra, $"La cifra «{Cita(cifra)}» no está en el CV de partida.",
                $"Quítala o usa una cifra que ya esté en el CV de partida. {ConLetra}");
        }

        // Una cantidad cuya cifra ya se ha apuntado arriba no se apunta dos veces; y un número con letra que va dentro
        // de una cantidad («quince años») es cosa de la cantidad.
        var cantidades = Cantidades(texto).ToList();
        foreach (var cantidad in cantidades.Where(c => !partida.Cantidades.Contains(c.Clave) && !cifrasNuevas.Contains(c.Clave.Split(' ')[0])))
            Apuntar(cantidad, $"La cantidad «{Cita(cantidad)}» no está en el CV de partida.",
                $"Quítala o usa una que ya esté en el CV de partida. {ConLetra}");
        foreach (var numero in NumerosConLetra(texto).Where(n => !partida.Cifras.Contains(n.Clave) && !cantidades.Any(c => c.Indice <= n.Indice && n.Indice < c.Indice + c.Largo)))
            Apuntar(numero, $"El número «{Cita(numero)}» no está en el CV de partida.",
                "Quítalo o usa un número que ya esté en el CV de partida, con cifra o con letra.");

        foreach (var idioma in Idiomas(texto).Where(i => !partida.Idiomas.Contains(i.Clave)))
            Apuntar(idioma, $"El idioma o nacionalidad «{Cita(idioma)}» no está en el CV de partida.",
                "Quítalo: solo valen los idiomas que ya están en el CV de partida.");
        foreach (var nivel in Niveles(texto, conIdioma).Where(n => !partida.Niveles.Contains(n.Clave)))
            Apuntar(nivel, $"El nivel de idioma «{Cita(nivel)}» no está en el CV de partida.",
                "Quítalo o deja el nivel tal como está en el CV de partida.");

        foreach (var web in DireccionesWeb(texto).Where(w => w.Clave.Length == 0 || !partida.DireccionesWeb.Contains(w.Clave)))
            Apuntar(web, "Hay una dirección web que no está en el CV de partida.",
                "Quítala: solo valen las direcciones web que ya están en el CV de partida.");
        foreach (var correo in Correos(texto).Where(c => !partida.Correos.Contains(c.Clave)))
            Apuntar(correo, "Hay un correo que no está en el CV de partida.", "Quítalo: solo vale el correo que ya está en el CV de partida.");
    }

    private const string ArregloDatosDelTramo =
        "Deja las fechas, los años y los niveles de idioma de este tramo tal como estaban: reescribe solo el resto.";

    /// <summary>
    /// Un texto corrido con un año o un nivel de idioma (el resumen de perfil) se puede reescribir
    /// (<see cref="ReglasTramo.EsFijo"/>), pero sus datos no cambian, aunque lo nuevo salga en otro sitio del documento:
    /// <list type="bullet">
    /// <item>los años, los mismos (ni otros ni menos: «2019 – 2022» no pasa a «2019 – actualidad»);</item>
    /// <item>los meses con su año, los mismos («enero de 2019» no pasa a «marzo de 2019»);</item>
    /// <item>los niveles de idioma, solo los que ya tenía, con su idioma («inglés B2» no pasa a «inglés C1» aunque el CV
    /// diga «francés C1», ni a «bilingüe», ni se añade «francés fluido»);</item>
    /// <item>los años, meses o décadas de experiencia, solo los que ya tenía («2 años» no pasa a «3 años»).</item>
    /// </list>
    /// Lo que no está en ningún sitio del documento ya lo apunta <see cref="ComprobarHechos"/>: aquí no se repite.
    /// </summary>
    private static void ComprobarDatosDelTramo(Tramo tramo, Texto texto, bool conIdioma, Hechos partida,
        Action<string?, string, string, string, bool> apuntar)
    {
        if (!ReglasTramo.LlevaAnioONivel(tramo.Nucleo)) return;
        var antes = Texto.De(tramo.Nucleo);
        string Cita(Hallazgo h) => texto.Limpio.Substring(h.Indice, h.Largo).Trim();
        void Apuntar(string cita, string problema) => apuntar(tramo.Id, cita, problema, ArregloDatosDelTramo, true);

        var anios = ReglasTramo.Anios(antes.Limpio);
        var aniosNuevos = ReglasTramo.Anios(texto.Limpio);
        foreach (var anio in aniosNuevos.Where(a => !anios.Contains(a) && partida.Cifras.Contains(a)))
            Apuntar(anio, $"El año «{anio}» no estaba en este tramo del documento de partida.");
        foreach (var anio in anios.Where(a => !aniosNuevos.Contains(a)))
            Apuntar("", $"Falta el año «{anio}», que estaba en este tramo del documento de partida.");

        var meses = ReglasTramo.MesesConAnio(antes.Limpio);
        var mesesNuevos = ReglasTramo.MesesConAnio(texto.Limpio);
        foreach (var mes in mesesNuevos.Where(m => !meses.Contains(m)))
            Apuntar("", $"La fecha «{mes}» no estaba en este tramo del documento de partida.");
        foreach (var mes in meses.Where(m => !mesesNuevos.Contains(m)))
            Apuntar("", $"Falta la fecha «{mes}», que estaba en este tramo del documento de partida.");

        var niveles = NivelesConIdioma(antes, conIdioma).Select(n => n.Clave).ToHashSet(StringComparer.Ordinal);
        foreach (var nivel in NivelesConIdioma(texto, conIdioma)
                     .Where(n => !niveles.Contains(n.Clave) && partida.Niveles.Contains(n.Clave[(n.Clave.IndexOf(':') + 1)..])))
            Apuntar(Cita(nivel), $"El nivel de idioma «{Cita(nivel)}» no estaba así en este tramo del documento de partida.");

        var experiencia = Cantidades(antes).Where(DeTiempo).Select(c => c.Clave).ToHashSet(StringComparer.Ordinal);
        foreach (var cantidad in Cantidades(texto).Where(c => DeTiempo(c) && !experiencia.Contains(c.Clave) && partida.Cantidades.Contains(c.Clave)))
            Apuntar(Cita(cantidad), $"La cantidad «{Cita(cantidad)}» no estaba en este tramo del documento de partida.");

        static bool DeTiempo(Hallazgo cantidad) => cantidad.Clave.EndsWith(" años", StringComparison.Ordinal)
            || cantidad.Clave.EndsWith(" meses", StringComparison.Ordinal) || cantidad.Clave.EndsWith(" decadas", StringComparison.Ordinal);
    }

    /// <summary>
    /// Los niveles de idioma con la clave «idioma:nivel». El idioma es el más cercano sin cruzar « y », « e », «,» ni «;»
    /// («francés C1 e inglés B2», «nivel B2 de inglés y C1 de francés»); si en su trozo no hay ninguno, el último que se
    /// nombra antes o, si no, el primero de después («Inglés:» y el nivel en otra frase); vacío si no nombra ninguno.
    /// </summary>
    private static IEnumerable<Hallazgo> NivelesConIdioma(Texto texto, bool conIdioma)
    {
        var idiomas = Idiomas(texto).ToList();
        var cortes = SeparadorDeIdiomas().Matches(texto.Plegado).Select(m => (Inicio: m.Index, Fin: m.Index + m.Length)).ToList();
        foreach (var nivel in Niveles(texto, conIdioma))
        {
            var desde = cortes.LastOrDefault(c => c.Fin <= nivel.Indice).Fin;
            var hasta = cortes.FirstOrDefault(c => c.Inicio >= nivel.Indice + nivel.Largo) is { Fin: > 0 } corte ? corte.Inicio : int.MaxValue;
            var idioma = idiomas.Where(i => i.Indice >= desde && i.Indice < hasta)
                             .OrderBy(i => Math.Abs(i.Indice - nivel.Indice)).Select(i => i.Clave).FirstOrDefault()
                         ?? idiomas.LastOrDefault(i => i.Indice < nivel.Indice).Clave ?? idiomas.FirstOrDefault().Clave ?? "";
            yield return nivel with { Clave = $"{idioma}:{nivel.Clave}" };
        }
    }

    // Lo que separa un idioma con su nivel de otro: « y », « e », «,» o «;».
    [GeneratedRegex(@"\s+[ye]\s+|[,;]", Opciones, TopeMs)]
    private static partial Regex SeparadorDeIdiomas();

    /// <summary>Un texto sin invisibles y en NFKC, y el mismo plegado para buscar en él (miden lo mismo).</summary>
    private readonly record struct Texto(string Limpio, string Plegado)
    {
        public static Texto De(string? texto)
        {
            var limpio = Limpiar(texto);
            return new Texto(limpio, Plegar(limpio));
        }
    }

    /// <summary>Un dato encontrado en un texto: la clave con la que se compara y dónde está.</summary>
    private readonly record struct Hallazgo(string Clave, int Indice, int Largo);

    /// <summary>Lo que ya dicen los documentos de partida.</summary>
    private sealed class Hechos
    {
        public HashSet<string> Cifras { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Cantidades { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Idiomas { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Niveles { get; } = new(StringComparer.Ordinal);
        public HashSet<string> DireccionesWeb { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Correos { get; } = new(StringComparer.Ordinal);

        public static Hechos De(string? empresaDestino, params IReadOnlyList<Tramo>[] documentos)
        {
            var hechos = new Hechos();
            hechos.Cifras.UnionWith(ReglasCandidatura.Cifras(Texto.De(empresaDestino)).Select(h => h.Clave));
            // Los párrafos son de cada documento: el «p1» del CV no es el «p1» de la carta.
            foreach (var parrafo in documentos.SelectMany(d => d.GroupBy(t => Parrafo(t.Id), StringComparer.Ordinal)))
            {
                var textos = parrafo.Select(t => Texto.De(t.Texto)).ToList();
                var conIdioma = textos.Any(t => Idioma().IsMatch(t.Plegado));
                foreach (var texto in textos)
                {
                    hechos.Cifras.UnionWith(ReglasCandidatura.Cifras(texto).Concat(NumerosConLetra(texto)).Select(h => h.Clave));
                    hechos.Cantidades.UnionWith(ReglasCandidatura.Cantidades(texto).Select(h => h.Clave));
                    hechos.Idiomas.UnionWith(ReglasCandidatura.Idiomas(texto).Select(h => h.Clave));
                    hechos.Niveles.UnionWith(ReglasCandidatura.Niveles(texto, conIdioma).Select(h => h.Clave));
                    hechos.DireccionesWeb.UnionWith(ReglasCandidatura.DireccionesWeb(texto).Select(h => h.Clave).Where(c => c.Length > 0));
                    hechos.Correos.UnionWith(ReglasCandidatura.Correos(texto).Select(h => h.Clave));
                }
            }
            return hechos;
        }
    }

    // El párrafo de un tramo: «p12» en «p12.t2».
    private static string Parrafo(string id) => id.IndexOf('.') is > 0 and var punto ? id[..punto] : id;

    // Cifras de dos o más dígitos. «30.000», «30,000» y «30000» son la misma; «3,5» y «3.5», también.
    private static IEnumerable<Hallazgo> Cifras(Texto texto) =>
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
    private static IEnumerable<Hallazgo> Cantidades(Texto texto)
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
    private static IEnumerable<Hallazgo> NumerosConLetra(Texto texto) =>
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

    private static IEnumerable<Hallazgo> Idiomas(Texto texto) =>
        from Match m in Idioma().Matches(texto.Plegado)
        select new Hallazgo(ClavesIdioma[m.Value], m.Index, m.Length);

    private static IEnumerable<Hallazgo> Niveles(Texto texto, bool conIdioma)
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
    private static IEnumerable<Hallazgo> DireccionesWeb(Texto texto)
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

    private static IEnumerable<Hallazgo> Correos(Texto texto) =>
        from Match m in Correo().Matches(texto.Plegado)
        select new Hallazgo(m.Value.Trim('.', ',', ';', ':', '(', ')', '<', '>'), m.Index, m.Length);

    // Lo que no puede quedar del nombre de la empresa de partida, ya plegado: el nombre entero (con y sin espacios,
    // como en el nombre del archivo) y sus palabras que la distinguen. Fuera lo que también está en «cvBase» o en
    // el nombre de la empresa de destino, y las palabras corrientes sueltas: de «Talent.com», «talent pool» no es un resto.
    private static IReadOnlyList<string> RestosEmpresa(DatosReglasCandidatura datos, string? textoCvBase)
    {
        var partida = NombresEmpresa.Normalizar(SinSueltos(datos.EmpresaCvPartida ?? ""));
        var destino = NombresEmpresa.Normalizar(SinSueltos(datos.EmpresaDestino ?? ""));
        if (partida.Length == 0 || partida == destino) return [];

        var deDestino = PalabrasDelNombre(destino);
        var cvBase = Texto.De(textoCvBase).Plegado;
        return FormasDelNombre(partida, 4)
            .Where(resto => !deDestino.Contains(resto) && (resto == partida || !PalabrasCorrientes.Contains(resto)) && IndiceDePalabra(cvBase, resto) < 0)
            .ToList();
    }

    // Las formas que nombran una empresa (su nombre ya normalizado): entero, con sus palabras separadas por un espacio
    // («mercedes benz io» en «mercedes-benz.io») y sin nada entre ellas (como en el nombre del archivo), y cada palabra que
    // la distingue (de «minimo» letras o más y que no sea genérica).
    private static IEnumerable<string> FormasDelNombre(string normalizado, int minimo)
    {
        var palabras = PalabrasDelNombre(normalizado);
        return new[] { normalizado, string.Join(' ', palabras), string.Concat(palabras) }
            .Concat(palabras.Where(p => p.Length >= minimo && !PalabrasGenericas.Contains(p)))
            .Where(f => f.Length > 0)
            .Distinct(StringComparer.Ordinal);
    }

    // Las formas que, en la carta, nombran la empresa de destino: las de FormasDelNombre sin los idiomas («inglés» no
    // nombra a «El Corte Inglés») y, si tiene tres palabras o más sin contar las de enlace, sus iniciales («BBVA»), que
    // solo cuentan en mayúsculas: «Compañía Operadora Nacional» no se nombra con «trabajaré con su equipo».
    private static List<FormaDeNombre> FormasDelDestino(string normalizado)
    {
        var significativas = PalabrasDelNombre(normalizado).Where(p => !PalabrasDeEnlace.Contains(p)).ToList();
        var iniciales = string.Concat(significativas.Select(p => p[0]));
        return FormasDelNombre(normalizado, 3)
            .Where(f => !ClavesIdioma.ContainsKey(f) && !OtrosIdiomas.Contains(f) && (significativas.Count < 3 || f != iniciales))
            .Select(f => new FormaDeNombre(f, null))
            .Concat(significativas.Count >= 3 ? [new FormaDeNombre(iniciales, iniciales.ToUpperInvariant())] : [])
            .ToList();
    }

    // Las palabras de un nombre: lo que queda entre lo que no es letra ni número («Mercedes-Benz.io», «Hewlett-Packard»).
    private static string[] PalabrasDelNombre(string normalizado) => NoAlfanumerico().Split(normalizado).Where(p => p.Length > 0).ToArray();

    [GeneratedRegex(@"[^\p{L}\p{Nd}]+", Opciones, TopeMs)]
    private static partial Regex NoAlfanumerico();

    /// <summary>
    /// Una forma del nombre de una empresa, plegada, y si es de una sola palabra, cómo se escribe: entonces solo cuenta con
    /// sus mayúsculas («Meta» o «META», no «mi meta es…»); y si solo lleva la inicial en mayúscula, tampoco a principio de
    /// frase, donde cualquier palabra la lleva («Atento a los detalles», no; «Trabajé en Atento», sí).
    /// </summary>
    private sealed record FormaDeNombre(string Plegado, string? Escrita)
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

    // Los nombres de las otras empresas (enteros y sin espacios, ya plegados) que no pueden salir en un tramo cambiado.
    // Fuera los de 1 o 2 letras, los que solo llevan palabras corrientes, la de destino y la de partida (de esa ya se
    // ocupan los restos), los que forman parte del nombre de destino y los que ya están en el CV de partida o en la
    // experiencia del perfil (un trabajo de verdad). La oferta no cuenta: su texto (descargado o pegado) no lo escribe la
    // persona, y no puede dar por bueno el nombre de otra empresa.
    private static IReadOnlyList<FormaDeNombre> NombresDeOtras(DatosReglasCandidatura datos)
    {
        if (datos.OtrasEmpresas.Count == 0) return [];
        var destino = NombresEmpresa.Normalizar(SinSueltos(datos.EmpresaDestino ?? ""));
        var partida = NombresEmpresa.Normalizar(SinSueltos(datos.EmpresaCvPartida ?? ""));
        var yaEstan = Texto.De(string.Join((char)10, datos.Cv.Select(t => t.Texto).Append(datos.TextoCvBase ?? ""))).Plegado;
        return datos.OtrasEmpresas
            .Select(n => (Original: Limpiar(n), Normalizado: NombresEmpresa.Normalizar(SinSueltos(n ?? ""))))
            .Where(n => n.Normalizado != destino && n.Normalizado != partida
                && !n.Normalizado.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(p => PalabrasGenericas.Contains(p) || PalabrasCorrientes.Contains(p)))
            .SelectMany(n => new[] { n.Normalizado, n.Normalizado.Replace(" ", "", StringComparison.Ordinal) }.Select(forma => new FormaDeNombre(forma,
                n.Normalizado.Contains(' ', StringComparison.Ordinal) ? null : PalabraEscrita(n.Original, n.Normalizado))))
            .Where(n => n.Plegado.Count(char.IsLetterOrDigit) > 2 && IndiceDePalabra(destino, n.Plegado) < 0 && IndiceDePalabra(yaEstan, n.Plegado) < 0)
            .DistinctBy(n => n.Plegado, StringComparer.Ordinal)
            .ToList();
    }

    // La palabra de «original» que, plegada, es «plegada» («Meta» en «Meta Platforms, Inc.» si es «meta»); null si no hay.
    private static string? PalabraEscrita(string original, string plegada) =>
        Palabra().Matches(original).Select(m => m.Value).FirstOrDefault(p => Plegar(p) == plegada);

    // Dónde está «palabra» en el texto sin ser parte de otra más larga; -1 si no está.
    private static int IndiceDePalabra(string plegado, string palabra) => IndicesDePalabra(plegado, palabra).FirstOrDefault(-1);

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
    private static int Saltos(string texto)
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
    private static string Limpiar(string? texto) => Textos.QuitarInvisibles(SinSueltos(texto ?? "")).Normalize(NormalizationForm.FormKC);

    // Medio par de sustitutos suelto o un código que no es de ningún carácter (los dos últimos del plano básico) pasan
    // a «?»: con ellos dentro, normalizar el texto lanza una excepción.
    private static string SinSueltos(string texto)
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
    private static string Plegar(string limpio) => string.Create(limpio.Length, limpio, static (destino, origen) =>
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

    private static string Recortar(string texto) =>
        texto.Length <= LargoMaximoCampo ? texto : Textos.Recortar(texto, LargoMaximoCampo - 1).TrimEnd() + "…";
}
