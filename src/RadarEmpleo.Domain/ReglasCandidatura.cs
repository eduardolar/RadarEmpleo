using System.Text.RegularExpressions;
using static RadarEmpleo.Domain.ReglasHechos;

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

    private const string ConLetra = "No la escribas tampoco con letra.";

    // El español, que no está en ClavesIdioma: tampoco nombra por sí solo una empresa («Banco Español de Crédito»).
    private static readonly HashSet<string> OtrosIdiomas = new(StringComparer.Ordinal) { "español", "espanol", "castellano", "spanish" };

    // Palabras de enlace de un nombre, que no cuentan para sus iniciales: «Caja de Ahorros del Mediterráneo» es «CAM».
    private static readonly HashSet<string> PalabrasDeEnlace = new(StringComparer.Ordinal)
    {
        "el", "la", "los", "las", "de", "del", "y", "e", "the", "and", "of", "for",
    };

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
        Hechos delCv() => HechosDe(datos.EmpresaDestino, datos.Cv);
        Hechos deLosDos() => HechosDe(datos.EmpresaDestino, datos.Cv, datos.Carta);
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
        foreach (var (tipo, hallazgo) in NuevosEn(texto, conIdioma, partida))
        {
            var cita = texto.Cita(hallazgo);
            var (problema, arreglo) = tipo switch
            {
                TipoHechoNuevo.Cifra => ($"La cifra «{cita}» no está en el CV de partida.",
                    $"Quítala o usa una cifra que ya esté en el CV de partida. {ConLetra}"),
                TipoHechoNuevo.Cantidad => ($"La cantidad «{cita}» no está en el CV de partida.",
                    $"Quítala o usa una que ya esté en el CV de partida. {ConLetra}"),
                TipoHechoNuevo.Numero => ($"El número «{cita}» no está en el CV de partida.",
                    "Quítalo o usa un número que ya esté en el CV de partida, con cifra o con letra."),
                TipoHechoNuevo.Idioma => ($"El idioma o nacionalidad «{cita}» no está en el CV de partida.",
                    "Quítalo: solo valen los idiomas que ya están en el CV de partida."),
                TipoHechoNuevo.Nivel => ($"El nivel de idioma «{cita}» no está en el CV de partida.",
                    "Quítalo o deja el nivel tal como está en el CV de partida."),
                TipoHechoNuevo.DireccionWeb => ("Hay una dirección web que no está en el CV de partida.",
                    "Quítala: solo valen las direcciones web que ya están en el CV de partida."),
                _ => ("Hay un correo que no está en el CV de partida.", "Quítalo: solo vale el correo que ya está en el CV de partida.")
            };
            apuntar(tramo, cita, problema, arreglo, true);
        }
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

    /// <summary>Lo que ya dicen los documentos de partida y el nombre de la empresa a la que se escribe.</summary>
    private static Hechos HechosDe(string? empresaDestino, params IReadOnlyList<Tramo>[] documentos)
    {
        var hechos = new Hechos();
        hechos.Cifras.UnionWith(Cifras(Texto.De(empresaDestino)).Select(h => h.Clave));
        // Los párrafos son de cada documento: el «p1» del CV no es el «p1» de la carta.
        foreach (var parrafo in documentos.SelectMany(d => d.GroupBy(t => Parrafo(t.Id), StringComparer.Ordinal)))
        {
            var textos = parrafo.Select(t => Texto.De(t.Texto)).ToList();
            var conIdioma = textos.Any(t => Idioma().IsMatch(t.Plegado));
            foreach (var texto in textos) hechos.Anadir(texto, conIdioma);
        }
        return hechos;
    }

    // El párrafo de un tramo: «p12» en «p12.t2».
    private static string Parrafo(string id) => id.IndexOf('.') is > 0 and var punto ? id[..punto] : id;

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
        return FormasDeOtras(datos.OtrasEmpresas, destino, partida, yaEstan);
    }

    private static string Recortar(string texto) =>
        texto.Length <= LargoMaximoCampo ? texto : Textos.Recortar(texto, LargoMaximoCampo - 1).TrimEnd() + "…";
}
