using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RadarEmpleo.Domain;

/// <summary>Un cambio que propone Claude: el texto nuevo de un tramo.</summary>
/// <param name="Tramo">El <see cref="Domain.Tramo.Id"/> del tramo que cambia.</param>
public sealed record CambioTramo(string Tramo, string Texto);

/// <summary>
/// Un fallo de una candidatura preparada, con los mismos campos que los del revisor (<c>documento</c>, <c>tramo</c>,
/// <c>cita</c>, <c>problema</c>, <c>arreglo</c>), porque los dos van a Claude en la corrección.
/// </summary>
/// <param name="Tramo">El tramo del fallo; null si es del documento entero (las páginas).</param>
/// <param name="Cita">El trozo del texto propuesto que falla; vacío si no hay ninguno que citar.</param>
public sealed record FalloCandidatura(TipoDocumento Documento, string? Tramo, string Cita, string Problema, string Arreglo);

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
    /// <summary>La empresa de esta candidatura: si es la misma que la del CV de partida, su nombre no es un resto.</summary>
    public string? EmpresaDestino { get; init; }
    /// <summary>El texto del CV base: lo que del nombre de la empresa de partida esté también ahí se puede quedar (un trabajo anterior).</summary>
    public string? TextoCvBase { get; init; }
}

/// <summary>
/// Las reglas que Claude no puede saltarse al redactar un CV y una carta, sin BD, sin reloj y sin IA: se comprueban
/// sobre los tramos de partida y los cambios propuestos, y lo que falla vuelve a Claude para que lo corrija.
/// <para>
/// <b>Lo que no se puede cazar así</b> (queda para el revisor y para Eduardo): un dato inventado escrito con palabras
/// (una tecnología, un cargo, «una década», «más de cinco años»), una cifra de un solo dígito sin «años» ni «meses»
/// detrás («equipo de 8 personas»), un nivel que ya tenía otro idioma («Francés C1» deja pasar «Inglés C1»), una
/// dirección web sin «http» ni «www.» («ejemplo punto com») y la empresa de partida escrita de otra manera.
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

    // Palabras del nombre de una empresa que no la distinguen: por sí solas no son un resto.
    private static readonly HashSet<string> PalabrasGenericas = new(StringComparer.Ordinal)
    {
        "grupo", "group", "sistemas", "systems", "software", "soluciones", "solutions", "servicios", "services",
        "consulting", "consultoria", "consultores", "tecnologia", "tecnologias", "technology", "technologies", "tech",
        "digital", "data", "labs", "global", "internacional", "international", "españa", "spain", "iberia", "europe",
        "europa", "banco", "bank", "seguros", "ingenieria", "informatica", "desarrollo", "para", "with",
    };

    private static readonly Dictionary<string, string> Numeros = new(StringComparer.Ordinal)
    {
        ["un"] = "1", ["uno"] = "1", ["una"] = "1", ["dos"] = "2", ["tres"] = "3", ["cuatro"] = "4", ["cinco"] = "5",
        ["seis"] = "6", ["siete"] = "7", ["ocho"] = "8", ["nueve"] = "9", ["diez"] = "10", ["once"] = "11",
        ["doce"] = "12", ["trece"] = "13", ["catorce"] = "14", ["quince"] = "15", ["dieciseis"] = "16",
        ["diecisiete"] = "17", ["dieciocho"] = "18", ["diecinueve"] = "19", ["veinte"] = "20", ["treinta"] = "30",
    };

    // Todas trabajan sobre el texto plegado (minúsculas, sin tildes, la «ñ» se queda): véase Plegar.
    [GeneratedRegex(@"(?<!\p{Nd})\p{Nd}+(?:[.,]\p{Nd}+)*", RegexOptions.CultureInvariant)]
    private static partial Regex Cifra();

    // El punto o la coma de los millares («30.000»): seguido de tres dígitos justos.
    [GeneratedRegex(@"[.,](?=[0-9]{3}(?![0-9]))", RegexOptions.CultureInvariant)]
    private static partial Regex SeparadorMillares();

    [GeneratedRegex(@"(?<![\p{L}\p{Nd}.,])(?<n>\p{Nd}+|un[oa]?|dos|tres|cuatro|cinco|seis|siete|ocho|nueve|diez|once|doce|trece|catorce|quince|dieciseis|diecisiete|dieciocho|diecinueve|veinte|treinta)\s*\+?\s*(?<u>años?|mes(?:es)?|years?|months?)(?![\p{L}\p{Nd}])",
        RegexOptions.CultureInvariant)]
    private static partial Regex Duracion();

    // Los niveles que no se pueden añadir nunca. El nombre del grupo es la clave con la que se comparan.
    [GeneratedRegex(@"(?<![\p{L}\p{Nd}])(?:(?<mcer>[abc]-?[12])\+?|(?<nativo>nativ[oa]s?|native)|(?<bilingue>bilingues?|bilingual)|(?<fluido>fluid[oa]s?|fluidez|fluent)|(?<avanzado>avanzad[oa]s?|advanced)|(?<proficiency>proficiency|proficient))(?![\p{L}\p{Nd}])",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex Nivel();

    // Palabras corrientes que solo son un nivel si el tramo habla de un idioma («inglés: nivel alto»).
    [GeneratedRegex(@"(?<![\p{L}\p{Nd}])(?:(?<alto>alt[oa])|(?<medio>medi[oa])|(?<intermedio>intermedi[oa]|intermediate)|(?<basico>basic[oa]?)|(?<profesional>profesional|professional)|(?<competente>competente))(?![\p{L}\p{Nd}])",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex NivelConIdioma();

    [GeneratedRegex(@"(?<![\p{L}\p{Nd}])(?:ingles|english|frances|french|aleman|german|italiano|italian|portugues|portuguese|catalan|valenciano|euskera|gallego|neerlandes|holandes|chino|japones|arabe|ruso)(?![\p{L}\p{Nd}])",
        RegexOptions.CultureInvariant)]
    private static partial Regex Idioma();

    // «http:», «https://» o «www.», también con espacios en medio («h t t p s : / /», «www . ejemplo»), y lo que les sigue.
    [GeneratedRegex(@"(?<![\p{L}\p{Nd}])(?<marca>h\s*t\s*t\s*p\s*s?\s*:(?:\s*/)*|w\s*w\s*w\s*\.)(?<resto>\S*)", RegexOptions.CultureInvariant)]
    private static partial Regex DireccionWeb();

    [GeneratedRegex(@"^(?:https?:/*)?(?:www\.)?", RegexOptions.CultureInvariant)]
    private static partial Regex PrefijoWeb();

    [GeneratedRegex(@"[\n\r\u2028\u2029]", RegexOptions.CultureInvariant)]
    private static partial Regex SaltoDeLinea();

    /// <summary>
    /// Los fallos de la propuesta, primero los del CV y luego los de la carta; vacío si no hay ninguno. De un cambio a
    /// un tramo que no existe o que es fijo solo se dice eso: su texto no se va a usar.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Unas páginas menores que 1.</exception>
    public static IReadOnlyList<FalloCandidatura> Comprobar(DatosReglasCandidatura datos)
    {
        ArgumentNullException.ThrowIfNull(datos);
        var fallos = new List<FalloCandidatura>();
        var restos = RestosEmpresa(datos);

        // En el CV solo vale lo que ya decía el CV de partida; en la carta, además, lo que ya decía la carta de partida.
        ComprobarDocumento(TipoDocumento.CV, datos.Cv, datos.CambiosCv, datos.PaginasCv, LargoMaximoCv,
            Hechos.De(datos.Cv), restos, fallos);
        ComprobarDocumento(TipoDocumento.Carta, datos.Carta, datos.CambiosCarta, datos.PaginasCarta, LargoMaximoCarta,
            Hechos.De(datos.Cv.Concat(datos.Carta)), restos, fallos);
        return fallos;
    }

    private static void ComprobarDocumento(TipoDocumento documento, IReadOnlyList<Tramo> tramos, IReadOnlyList<CambioTramo> cambios,
        int? paginas, int largoMaximo, Hechos partida, IReadOnlyList<string> restos, List<FalloCandidatura> fallos)
    {
        void Apuntar(string? tramo, string cita, string problema, string arreglo)
        {
            var fallo = new FalloCandidatura(documento, tramo, Recortar(cita.Trim()), Recortar(problema), Recortar(arreglo));
            if (!fallos.Contains(fallo)) fallos.Add(fallo);
        }

        if (paginas is { } cuantas)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(cuantas, 1, nameof(paginas));
            if (cuantas > 1)
                Apuntar(null, "", $"{(documento == TipoDocumento.CV ? "El CV" : "La carta")} ocupa {cuantas} páginas y tiene que caber en una.",
                    "Acorta los tramos que has cambiado hasta que quepa en una página.");
        }

        var porId = new Dictionary<string, Tramo>(StringComparer.Ordinal);
        foreach (var tramo in tramos) porId.TryAdd(tramo.Id, tramo);
        var nuevos = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var cambio in cambios)
        {
            var texto = cambio.Texto ?? "";
            if (!porId.TryGetValue(cambio.Tramo ?? "", out var tramo))
            {
                Apuntar(cambio.Tramo, texto, $"El tramo «{cambio.Tramo}» no existe en este documento.",
                    "Usa solo los identificadores de tramo que se te han dado, tal como están escritos.");
                continue;
            }
            if (tramo.Fijo)
            {
                Apuntar(tramo.Id, texto, $"El tramo «{tramo.Id}» es fijo y no se puede cambiar.",
                    "Quita este cambio: los tramos fijos se quedan como están.");
                continue;
            }
            if (!nuevos.TryAdd(tramo.Id, texto))
            {
                Apuntar(tramo.Id, texto, $"El tramo «{tramo.Id}» tiene más de un cambio.", "Deja un solo cambio por tramo.");
                continue;
            }

            if (texto.Length > largoMaximo)
                Apuntar(tramo.Id, texto, $"El texto tiene {texto.Length} caracteres y el máximo de un tramo es {largoMaximo}.",
                    $"Acórtalo a {largoMaximo} caracteres como mucho.");
            if (Textos.PrimerInvisible(texto) is { } invisible)
                Apuntar(tramo.Id, Textos.QuitarInvisibles(texto), $"El texto lleva un carácter que no se ve (U+{(int)invisible:X4}).",
                    "Escribe el texto solo con letras, cifras, espacios y signos de puntuación corrientes.");
            if (SaltoDeLinea().IsMatch(texto))
                Apuntar(tramo.Id, texto, "El texto lleva un salto de línea y un tramo es una sola línea.",
                    "Escríbelo seguido, sin saltos de línea.");

            ComprobarHechos(tramo.Id, texto, partida, Apuntar);
        }

        // Los restos de la empresa se miran en el documento como va a quedar: también en lo que Claude no ha tocado.
        foreach (var tramo in tramos)
        {
            var cambiado = nuevos.TryGetValue(tramo.Id, out var nuevo);
            var limpio = Limpiar(cambiado ? nuevo : tramo.Texto);
            var plegado = Plegar(limpio);
            foreach (var resto in restos)
            {
                var donde = IndiceDePalabra(plegado, resto);
                if (donde < 0) continue;
                Apuntar(tramo.Id, limpio.Substring(donde, resto.Length),
                    "Queda el nombre de la empresa para la que se hizo el documento de partida.",
                    tramo.Fijo ? "Está en un tramo fijo, que no puedes cambiar: hace falta otro documento de partida."
                        : cambiado ? "Quita ese nombre del texto." : "Reescribe este tramo sin ese nombre.");
                break;
            }
        }
    }

    private static void ComprobarHechos(string tramo, string texto, Hechos partida, Action<string?, string, string, string> apuntar)
    {
        var limpio = Limpiar(texto);
        var plegado = Plegar(limpio);
        string Cita(Hallazgo h) => limpio.Substring(h.Indice, h.Largo).Trim();

        var cifrasNuevas = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cifra in Cifras(plegado).Where(c => !partida.Cifras.Contains(c.Clave)))
        {
            cifrasNuevas.Add(cifra.Clave);
            apuntar(tramo, Cita(cifra), $"La cifra «{Cita(cifra)}» no está en el CV de partida.",
                "Quítala o usa una cifra que ya esté en el CV de partida.");
        }
        // Una duración cuya cifra ya se ha apuntado arriba no se apunta dos veces.
        foreach (var duracion in Duraciones(plegado).Where(d => !partida.Duraciones.Contains(d.Clave) && !cifrasNuevas.Contains(d.Clave.Split(' ')[0])))
            apuntar(tramo, Cita(duracion), $"La duración «{Cita(duracion)}» no está en el CV de partida.",
                "Quítala o usa una duración que ya esté en el CV de partida.");
        foreach (var idioma in Idiomas(plegado).Where(i => !partida.Idiomas.Contains(i.Clave)))
            apuntar(tramo, Cita(idioma), $"El idioma «{Cita(idioma)}» no está en el CV de partida.",
                "Quita ese idioma: solo valen los que ya están en el CV de partida.");
        foreach (var nivel in Niveles(plegado).Where(n => !partida.Niveles.Contains(n.Clave)))
            apuntar(tramo, Cita(nivel), $"El nivel de idioma «{Cita(nivel)}» no está en el CV de partida.",
                "Quítalo o deja el nivel tal como está en el CV de partida.");
        foreach (var web in DireccionesWeb(plegado).Where(w => w.Clave.Length == 0 || !partida.DireccionesWeb.Contains(w.Clave)))
            apuntar(tramo, Cita(web), "Hay una dirección web que no está en el CV de partida.",
                "Quítala: solo valen las direcciones web que ya están en el CV de partida.");
    }

    /// <summary>Un dato encontrado en un texto plegado: la clave con la que se compara y dónde está.</summary>
    private readonly record struct Hallazgo(string Clave, int Indice, int Largo);

    /// <summary>Lo que ya dicen los documentos de partida.</summary>
    private sealed class Hechos
    {
        public HashSet<string> Cifras { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Duraciones { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Idiomas { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Niveles { get; } = new(StringComparer.Ordinal);
        public HashSet<string> DireccionesWeb { get; } = new(StringComparer.Ordinal);

        public static Hechos De(IEnumerable<Tramo> tramos)
        {
            var hechos = new Hechos();
            foreach (var tramo in tramos)
            {
                var plegado = Plegar(Limpiar(tramo.Texto));
                hechos.Cifras.UnionWith(ReglasCandidatura.Cifras(plegado).Select(h => h.Clave));
                hechos.Duraciones.UnionWith(ReglasCandidatura.Duraciones(plegado).Select(h => h.Clave));
                hechos.Idiomas.UnionWith(ReglasCandidatura.Idiomas(plegado).Select(h => h.Clave));
                hechos.Niveles.UnionWith(ReglasCandidatura.Niveles(plegado).Select(h => h.Clave));
                hechos.DireccionesWeb.UnionWith(ReglasCandidatura.DireccionesWeb(plegado).Select(h => h.Clave).Where(c => c.Length > 0));
            }
            return hechos;
        }
    }

    // Cifras de dos o más dígitos. «30.000», «30,000» y «30000» son la misma; «3,5» y «3.5», también.
    private static IEnumerable<Hallazgo> Cifras(string plegado) =>
        from Match m in Cifra().Matches(plegado)
        where m.Value.Count(char.IsDigit) >= 2
        select new Hallazgo(SeparadorMillares().Replace(Ascii(m.Value), "").Replace('.', ','), m.Index, m.Length);

    // «5 años», «5+ años» y «cinco años» son la misma duración: «5 años».
    private static IEnumerable<Hallazgo> Duraciones(string plegado) =>
        from Match m in Duracion().Matches(plegado)
        let n = m.Groups["n"].Value
        let numero = Numeros.TryGetValue(n, out var enCifra) ? enCifra : Ascii(n).TrimStart('0')
        select new Hallazgo($"{numero} {(m.Groups["u"].Value[0] is 'a' or 'y' ? "años" : "meses")}", m.Index, m.Length);

    private static IEnumerable<Hallazgo> Idiomas(string plegado) =>
        from Match m in Idioma().Matches(plegado)
        select new Hallazgo(m.Value, m.Index, m.Length);

    private static IEnumerable<Hallazgo> Niveles(string plegado)
    {
        foreach (var hallazgo in ConClaveDeGrupo(Nivel(), plegado)) yield return hallazgo;
        if (!Idioma().IsMatch(plegado)) yield break;
        foreach (var hallazgo in ConClaveDeGrupo(NivelConIdioma(), plegado)) yield return hallazgo;
    }

    private static IEnumerable<Hallazgo> ConClaveDeGrupo(Regex regla, string plegado)
    {
        var grupos = regla.GetGroupNames().Where(g => g != "0").ToArray();
        foreach (Match m in regla.Matches(plegado))
        {
            var grupo = grupos.First(g => m.Groups[g].Success);
            // En el Marco Europeo la clave es el nivel mismo («c1»), sin guion ni «+».
            yield return new Hallazgo(grupo == "mcer" ? m.Groups[grupo].Value.Replace("-", "") : grupo, m.Index, m.Length);
        }
    }

    // La clave es la dirección sin «http(s)://», sin «www.» y sin la puntuación del final. Queda vacía, y entonces
    // nunca vale, si la marca va con espacios en medio o no lleva nada pegado detrás («www . ejemplo . com»).
    private static IEnumerable<Hallazgo> DireccionesWeb(string plegado) =>
        from Match m in DireccionWeb().Matches(plegado)
        let marca = m.Groups["marca"].Value
        let clave = marca.Any(char.IsWhiteSpace) ? "" : PrefijoWeb().Replace(marca + m.Groups["resto"].Value, "").TrimEnd('.', ',', ';', ':', ')', '/')
        select new Hallazgo(clave, m.Index, m.Length);

    // Lo que no puede quedar del nombre de la empresa de partida, ya plegado: el nombre entero (con y sin espacios,
    // como en el nombre del archivo) y sus palabras que la distinguen. Fuera lo que también está en el CV base o en
    // el nombre de la empresa de destino.
    private static IReadOnlyList<string> RestosEmpresa(DatosReglasCandidatura datos)
    {
        var partida = NombresEmpresa.Normalizar(datos.EmpresaCvPartida);
        var destino = NombresEmpresa.Normalizar(datos.EmpresaDestino);
        if (partida.Length == 0 || partida == destino) return [];

        var palabras = partida.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var deDestino = destino.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var cvBase = Plegar(Limpiar(datos.TextoCvBase));
        return new[] { partida, string.Concat(palabras) }
            .Concat(palabras.Where(p => p.Length >= 4 && !PalabrasGenericas.Contains(p) && !deDestino.Contains(p)))
            .Distinct(StringComparer.Ordinal)
            .Where(resto => IndiceDePalabra(cvBase, resto) < 0)
            .ToList();
    }

    // Dónde está «palabra» en el texto sin ser parte de otra más larga; -1 si no está.
    private static int IndiceDePalabra(string plegado, string palabra)
    {
        for (var i = plegado.IndexOf(palabra, StringComparison.Ordinal); i >= 0; i = plegado.IndexOf(palabra, i + 1, StringComparison.Ordinal))
        {
            var fin = i + palabra.Length;
            if ((i == 0 || !char.IsLetterOrDigit(plegado[i - 1])) && (fin == plegado.Length || !char.IsLetterOrDigit(plegado[fin])))
                return i;
        }
        return -1;
    }

    // Sin invisibles y en NFKC: los dígitos y las letras de ancho completo o en superíndice pasan a los corrientes.
    private static string Limpiar(string? texto) => Textos.QuitarInvisibles(texto ?? "").Normalize(NormalizationForm.FormKC);

    /// <summary>
    /// Minúsculas y sin tildes ni diéresis (la «ñ» se queda), carácter a carácter: el resultado mide lo mismo que
    /// <paramref name="limpio"/> (ya en NFKC), así que un índice suyo vale para citar el texto limpio.
    /// </summary>
    private static string Plegar(string limpio) => string.Create(limpio.Length, limpio, static (destino, origen) =>
    {
        for (var i = 0; i < origen.Length; i++)
        {
            var c = char.ToLowerInvariant(origen[i]);
            if (c > '\u007F' && c != 'ñ' && !char.IsSurrogate(c))
            {
                var suelto = c.ToString().Normalize(NormalizationForm.FormD);
                if (suelto.Length > 1 && CharUnicodeInfo.GetUnicodeCategory(suelto[1]) == UnicodeCategory.NonSpacingMark) c = suelto[0];
            }
            destino[i] = c;
        }
    });

    // Los dígitos de cualquier escritura («١٥»), en los del 0 al 9.
    private static string Ascii(string cifra) =>
        string.Concat(cifra.Select(c => char.IsDigit(c) ? (char)('0' + CharUnicodeInfo.GetDecimalDigitValue(c)) : c));

    private static string Recortar(string texto) =>
        texto.Length <= LargoMaximoCampo ? texto : Textos.Recortar(texto, LargoMaximoCampo - 1).TrimEnd() + "…";
}
