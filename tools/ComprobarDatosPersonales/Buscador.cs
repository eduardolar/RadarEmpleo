using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RadarEmpleo.ComprobarDatosPersonales;

/// <summary>
/// Un dato encontrado. <see cref="Tapado"/> nunca lleva el dato entero, y con la lista privada va vacío. <see cref="Dato"/>
/// solo sirve para no juntar datos distintos que se tapan igual: nunca se escribe. Línea 0: dentro de un binario; -1: sin
/// línea (el nombre de un archivo).
/// </summary>
public sealed record Hallazgo(string Origen, int Linea, string Tipo, string Tapado, string Dato)
{
    public override string ToString() =>
        $"{Origen}{(Linea > 0 ? $":{Linea}" : Linea == 0 ? ":binario" : "")} · {Tipo}{(Tapado.Length > 0 ? $" · {Tapado}" : "")}";
}

/// <summary>Busca los patrones genéricos (línea a línea) y la lista privada (en todo el texto), sin tocar el disco.</summary>
public sealed class Buscador
{
    public const string TipoPrivado = "lista privada";

    public const string MensajePermitidoPrivado =
        "permitidos.json: alguna excepción coincide con una entrada de la lista privada (no se dice cuál). Un dato real se quita, no se permite.";

    /// <summary>Las entradas que son solo cifras necesitan al menos estas: con menos, saltarían en cualquier número.</summary>
    public const int MinimoCifras = 6;

    // Un separador débil une dos grupos de cifras («3.28.001»); cualquier otra cosa que no sea una cifra los separa.
    private const string SeparadoresDebiles = ".,-/:";

    // Las cifras de un teléfono español sin el prefijo: solo a ellas se les puede pegar un «34» delante.
    private const int CifrasTelefono = 9;

    private const string LetrasDni = "TRWAGMYFPDXBNJZSQVHLCKE";
    private const string SeparadoresCifras = " \t\r.-()/+\u00A0\u202F";
    private static readonly string[] DominiosReservados = ["example", "ejemplo"];
    private static readonly string[] TldReservados = ["test", "invalid", "example", "localhost"];
    // Los buzones de servicio de github.com con los que GitHub firma los commits de sus bots (el «Signed-off-by» de
    // Dependabot lleva el de soporte): no son de nadie. Solo estos dos y solo en github.com exacto; cualquier otro buzón de
    // github.com sigue saliendo. Las de los bots en users.noreply.github.com («<id>+<login>[bot]») ni siquiera encajan en el
    // patrón (los corchetes no caben), y las de personas ahí siguen saliendo como cualquier correo.
    private const string DominioGitHub = "github.com";
    private static readonly string[] BuzonesServicioGitHub = ["support", "noreply"];
    private static readonly ConcurrentDictionary<char, string> Descompuestos = new();

    private readonly Configuracion _config;
    private readonly string? _rutaPermitidos;
    private readonly string[] _privados, _privadosCifras;

    /// <param name="privados">Las entradas de la lista privada.</param>
    /// <param name="rutaPermitidos">El <c>permitidos.json</c> en uso, relativo a lo que se revisa (con «/»), si está dentro.</param>
    public Buscador(Configuracion config, IEnumerable<string> privados, string? rutaPermitidos = null)
    {
        _config = config;
        _rutaPermitidos = rutaPermitidos?.Replace('\\', '/');
        var normalizados = privados.Select(p => Normalizar(p).Texto.Trim()).Where(p => p.Length > 0).Distinct().ToList();
        var cifras = normalizados.Where(EsCifras).Select(p => string.Concat(p.Where(char.IsAsciiDigit))).ToList();
        PrivadosCortos = cifras.Count(c => c.Length < MinimoCifras);
        _privadosCifras = [.. cifras.Where(c => c.Length >= MinimoCifras).SelectMany(ConYSinPrefijo).Distinct()];
        _privados = [.. normalizados.Where(p => !EsCifras(p))];
        // Una excepción nunca puede tapar un dato de la lista privada: sería publicarlo en el repositorio. No se dice cuál:
        // con el log público y permitidos.json a la vista, eso diría qué hay en la lista.
        if (config.Permitidos.Any(p => BuscarPrivados("", p.Permitido.Texto, 1).Any()))
            throw new ErrorConfiguracion(MensajePermitidoPrivado);
    }

    public bool HayListaPrivada => _privados.Length + _privadosCifras.Length > 0;

    /// <summary>Cuántas entradas de solo cifras se han ignorado por cortas (nunca cuáles).</summary>
    public int PrivadosCortos { get; }

    // Un teléfono con +34 o 0034 delante también se busca sin el prefijo.
    private static IEnumerable<string> ConYSinPrefijo(string cifras)
    {
        yield return cifras;
        if (cifras.Length == 11 && cifras.StartsWith("34")) yield return cifras[2..];
        if (cifras.Length == 13 && cifras.StartsWith("0034")) yield return cifras[4..];
    }

    /// <summary>
    /// Busca en un texto. <paramref name="archivo"/> es la ruta (con «/») para las excepciones. Un dato de los patrones en
    /// una línea que también toca la lista privada sale solo como «lista privada»: su máscara enseñaría cifras de ella.
    /// </summary>
    public IEnumerable<Hallazgo> Buscar(string archivo, string origen, string texto, bool binario)
    {
        var privadas = LineasPrivadas(texto, binario ? 0 : 1);
        var lineas = texto.Split('\n');
        List<Hallazgo> hallazgos = [];
        for (var i = 0; i < lineas.Length; i++)
            hallazgos.AddRange(BuscarPatrones(archivo, origen, lineas[i], binario ? 0 : i + 1, privadas));
        hallazgos.AddRange(privadas.Select(r => Privado(origen, r.Desde)));
        return hallazgos.Distinct();
    }

    public IEnumerable<Hallazgo> BuscarLinea(string archivo, string origen, string linea, int numero)
    {
        var privadas = LineasPrivadas(linea, numero);
        return BuscarPatrones(archivo, origen, linea, numero, privadas).Concat(privadas.Select(r => Privado(origen, r.Desde))).Distinct();
    }

    private static Hallazgo Privado(string origen, int linea) => new(origen, linea, TipoPrivado, "", "");

    private IEnumerable<Hallazgo> BuscarPatrones(string archivo, string origen, string linea, int numero, List<(int Desde, int Hasta)> privadas) =>
        Coincidencias(archivo, linea).Select(c => privadas.Any(r => r.Desde <= numero && numero <= r.Hasta)
            ? Privado(origen, numero)
            : new Hallazgo(origen, numero, c.Tipo, c.Tapado, c.Coincidencia.Value));

    // Cada dato de los patrones con su posición en la línea. Los espacios duros (NBSP, U+202F) cuentan como espacios: un
    // teléfono escrito con ellos también sale (la longitud no cambia, así que las posiciones valen para el original).
    private IEnumerable<(Match Coincidencia, string Tipo, string Tapado)> Coincidencias(string archivo, string linea)
    {
        archivo = archivo.Replace('\\', '/');
        linea = linea.Replace('\u00A0', ' ').Replace('\u202F', ' ');
        foreach (var p in _config.Patrones)
        {
            if (p.PermitidoEn.Any(g => g.IsMatch(archivo))) continue;
            foreach (Match m in p.Expresion.Matches(linea))
            {
                var valor = m.Groups["valor"] is { Success: true } g ? g : (Group)m;
                if (p.Ignorar.Contains(valor.Value) || !Valido(p.Patron.Validacion, m) || Permitido(archivo, m.Value)) continue;
                yield return (m, p.Patron.Tipo, m.Value[..(valor.Index - m.Index)] + Tapar(valor.Value) + m.Value[(valor.Index - m.Index + valor.Length)..]);
            }
        }
    }

    private IEnumerable<Hallazgo> BuscarPrivados(string origen, string texto, int primeraLinea) =>
        LineasPrivadas(texto, primeraLinea).Select(r => Privado(origen, r.Desde));

    /// <summary>
    /// Las líneas (de la primera a la última) de cada dato de la lista privada, sin tildes, mayúsculas ni espacios raros, y
    /// aunque el dato esté partido en dos líneas. Las entradas que son solo cifras se buscan entre las cifras del texto sin
    /// separadores. Nunca enseña nada del dato.
    /// </summary>
    private List<(int Desde, int Hasta)> LineasPrivadas(string texto, int primeraLinea)
    {
        List<(int Desde, int Hasta)> lineas = [];
        if (!HayListaPrivada) return lineas;
        var (plano, saltos) = Normalizar(texto);
        foreach (var privado in _privados)
        {
            for (var i = plano.IndexOf(privado, StringComparison.Ordinal); i >= 0; i = plano.IndexOf(privado, i + 1, StringComparison.Ordinal))
            {
                // Solo palabras enteras: un apellido corto no puede saltar dentro de otra palabra.
                var fin = i + privado.Length;
                if (i > 0 && char.IsLetterOrDigit(plano[i - 1]) || fin < plano.Length && char.IsLetterOrDigit(plano[fin])) continue;
                lineas.Add((Linea(saltos, i, primeraLinea), Linea(saltos, fin - 1, primeraLinea)));
            }
        }
        if (_privadosCifras.Length == 0) return lineas;
        var (cifras, posiciones, saltosCifras) = Cifras(texto);
        foreach (var privado in _privadosCifras)
        {
            for (var i = cifras.IndexOf(privado, StringComparison.Ordinal); i >= 0; i = cifras.IndexOf(privado, i + 1, StringComparison.Ordinal))
            {
                // Tiene que empezar y acabar donde empieza y acaba un grupo de cifras: «280012» no está en «12800121» ni en
                // «3.280.012». Y cada grupo, de dos cifras o más: en un SVG («M2 8 0 0 1 2») no hay ningún dato.
                if (!Limite(texto, posiciones[i] - 1, -1) && !(privado.Length == CifrasTelefono && TrasPrefijo(texto, posiciones[i]))
                    || !Limite(texto, posiciones[i + privado.Length - 1] + 1, 1)
                    || !GruposDeDosOMas(posiciones, i, privado.Length)) continue;
                lineas.Add((Linea(saltosCifras, i, primeraLinea), Linea(saltosCifras, i + privado.Length - 1, primeraLinea)));
            }
        }
        return lineas;
    }

    // Si las cifras desde «inicio» (de «cuantas») van en grupos de al menos dos (dos cifras seguidas en el original).
    private static bool GruposDeDosOMas(List<int> posiciones, int inicio, int cuantas)
    {
        var grupo = 1;
        for (var k = inicio + 1; k < inicio + cuantas; k++)
        {
            if (posiciones[k] == posiciones[k - 1] + 1) { grupo++; continue; }
            if (grupo < 2) return false;
            grupo = 1;
        }
        return grupo >= 2;
    }

    // Un prefijo de país pegado delante también es un límite: «+34-612…», «0034.612…» o «+34612…» (con un «+», un
    // separador o nada antes del prefijo). Solo para un teléfono (9 cifras): con otra entrada, «34» delante es otra cifra.
    private static bool TrasPrefijo(string texto, int inicio)
    {
        var fin = inicio - 1;
        if (fin >= 0 && (SeparadoresDebiles.Contains(texto[fin]) || char.IsWhiteSpace(texto[fin]))) fin--;
        foreach (var prefijo in (string[])["0034", "34"])
        {
            var desde = fin - prefijo.Length + 1;
            if (desde < 0 || string.CompareOrdinal(texto, desde, prefijo, 0, prefijo.Length) != 0) continue;
            var antes = desde - 1;
            if (antes < 0 || texto[antes] == '+' || !char.IsAsciiDigit(texto[antes]) && !SeparadoresDebiles.Contains(texto[antes])) return true;
        }
        return false;
    }

    // Si lo que hay junto a un grupo de cifras (en «posicion», mirando hacia «paso») lo cierra: nada, o algo que no es una
    // cifra ni un separador débil seguido de otra cifra.
    private static bool Limite(string texto, int posicion, int paso)
    {
        if (posicion < 0 || posicion >= texto.Length) return true;
        if (char.IsAsciiDigit(texto[posicion])) return false;
        var siguiente = posicion + paso;
        return !SeparadoresDebiles.Contains(texto[posicion]) || siguiente < 0 || siguiente >= texto.Length || !char.IsAsciiDigit(texto[siguiente]);
    }

    private static int Linea(List<int> saltos, int posicion, int primera) =>
        primera <= 0 ? primera : primera + saltos.Count(s => s <= posicion);

    /// <summary>
    /// Tapa un dato: deja la primera y las dos últimas letras o cifras (con más de 4) y los separadores.
    /// «600 000 045» → «6** *** *45». Los muy largos se cortan.
    /// </summary>
    public static string Tapar(string dato)
    {
        var total = dato.Count(char.IsLetterOrDigit);
        var vistas = 0;
        var sb = new StringBuilder(dato.Length);
        foreach (var c in dato)
        {
            if (!char.IsLetterOrDigit(c)) { sb.Append(c); continue; }
            vistas++;
            sb.Append(total > 4 && (vistas == 1 || vistas > total - 2) ? c : '*');
        }
        return sb.Length > 40 ? sb.ToString(0, 40) + "…" : sb.ToString();
    }

    /// <summary>
    /// Minúsculas, FormKD sin tildes, sin caracteres de formato (los de ancho cero) y cualquier espacio o salto como un
    /// solo espacio. Los no-caracteres (U+FFFE, U+FFFF, U+FDD0-FDEF) también cuentan como espacio: FormKD no los acepta.
    /// Nunca lanza, sea cual sea el texto. <c>Saltos</c>: dónde había un salto de línea, para saber la línea de cada posición.
    /// </summary>
    public static (string Texto, List<int> Saltos) Normalizar(string texto)
    {
        var sb = new StringBuilder(texto.Length);
        var saltos = new List<int>();
        foreach (var c in texto)
        {
            if (c == '\n') saltos.Add(sb.Length);
            if (char.IsWhiteSpace(c) || NoCaracter(c))
            {
                if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
            }
            // Emojis y demás fuera del plano básico (también sus no-caracteres, como U+1FFFE) y las mitades sueltas: tal
            // cual, sin normalizar.
            else if (char.IsSurrogate(c)) sb.Append(c);
            else if (c < 128) sb.Append(char.ToLowerInvariant(c));
            else if (char.GetUnicodeCategory(c) != UnicodeCategory.Format) sb.Append(Descompuestos.GetOrAdd(c, Descomponer));
        }
        return (sb.ToString(), saltos);
    }

    private static bool NoCaracter(char c) => c is >= '\uFDD0' and <= '\uFDEF' or '\uFFFE' or '\uFFFF';

    // Un carácter en FormKD, sin tildes y en minúsculas. Si .NET no sabe normalizarlo, tal cual: un carácter raro nunca
    // puede parar la comprobación entera.
    private static string Descomponer(char c)
    {
        string descompuesto;
        try { descompuesto = c.ToString().Normalize(NormalizationForm.FormKD); }
        catch (ArgumentException) { descompuesto = c.ToString(); }
        return string.Concat(descompuesto.Where(d => char.GetUnicodeCategory(d) != UnicodeCategory.NonSpacingMark).Select(char.ToLowerInvariant));
    }

    // Las cifras del texto sin separadores (cualquier otra cosa corta), con la posición de cada una en el original.
    private static (string Texto, List<int> Posiciones, List<int> Saltos) Cifras(string texto)
    {
        var sb = new StringBuilder();
        var posiciones = new List<int>();
        var saltos = new List<int>();
        for (var i = 0; i < texto.Length; i++)
        {
            var c = texto[i];
            if (c == '\n') saltos.Add(sb.Length);
            else if (char.IsAsciiDigit(c) || !SeparadoresCifras.Contains(c) && (sb.Length == 0 || sb[^1] != '|'))
            {
                sb.Append(char.IsAsciiDigit(c) ? c : '|');
                posiciones.Add(i);
            }
        }
        return (sb.ToString(), posiciones, saltos);
    }

    private static bool EsCifras(string entrada) =>
        entrada.Any(char.IsAsciiDigit) && entrada.All(c => char.IsAsciiDigit(c) || SeparadoresCifras.Contains(c));

    /// <summary>
    /// Una ruta con sus datos tapados, buscados en la ruta entera (un dato puede cruzar «/»). Los de un patrón se tapan en su
    /// sitio, como en los hallazgos; los que se solapan, la unión entera; si lleva algo de la lista privada, se tapa entera.
    /// </summary>
    public string TaparRuta(string ruta)
    {
        if (BuscarPrivados("", ruta, 1).Any()) return RutaTapada;
        var trozos = Coincidencias(ruta, ruta)
            .Select(c => (Inicio: c.Coincidencia.Index, Fin: c.Coincidencia.Index + c.Coincidencia.Length, c.Tapado))
            .OrderBy(c => c.Inicio).ToList();
        var sb = new StringBuilder();
        var hasta = 0;
        for (var k = 0; k < trozos.Count;)
        {
            var (inicio, fin, tapado) = trozos[k];
            var juntos = 1;
            for (; k + juntos < trozos.Count && trozos[k + juntos].Inicio < fin; juntos++) fin = Math.Max(fin, trozos[k + juntos].Fin);
            sb.Append(ruta, hasta, inicio - hasta).Append(juntos == 1 ? tapado : Tapar(ruta[inicio..fin]));
            (hasta, k) = (fin, k + juntos);
        }
        return sb.Append(ruta, hasta, ruta.Length - hasta).ToString();
    }

    public const string RutaTapada = "(ruta tapada)";

    /// <summary>La letra de control de un DNI (8 cifras) o un NIE (X, Y o Z y 7 cifras), con o sin puntos.</summary>
    public static bool DniValido(string texto)
    {
        var limpio = texto.Replace(" ", "").Replace("-", "").Replace(".", "").ToUpperInvariant();
        if (limpio.Length != 9) return false;
        var cifras = "XYZ".IndexOf(limpio[0]) is var nie and >= 0 ? nie + limpio[1..8] : limpio[..8];
        return int.TryParse(cifras, out var numero) && LetrasDni[numero % 23] == limpio[8];
    }

    /// <summary>Los dominios reservados para ejemplos: example.*, ejemplo.*, .test, .invalid, .example y localhost.</summary>
    public static bool DominioReservado(string dominio)
    {
        var partes = dominio.ToLowerInvariant().Split('.');
        return partes[^1] is var tld && TldReservados.Contains(tld) || partes[..^1].Any(DominiosReservados.Contains);
    }

    private static bool Valido(string? validacion, Match m) => validacion switch
    {
        "dni" => DniValido(m.Value),
        "correo" => !DominioReservado(m.Groups["dominio"].Value) && !ServicioGitHub(m),
        _ => true
    };

    private static bool ServicioGitHub(Match m) =>
        m.Groups["dominio"].Value.Equals(DominioGitHub, StringComparison.OrdinalIgnoreCase)
        && BuzonesServicioGitHub.Contains(m.Value[..m.Value.IndexOf('@')], StringComparer.OrdinalIgnoreCase);

    /// <summary>Si permitidos.json permite ese texto exacto en ese archivo (por ejemplo, un aviso ya revisado a mano).</summary>
    public bool EstaPermitido(string archivo, string texto) => Permitido(archivo.Replace('\\', '/'), texto);

    // En el permitidos.json en uso, los textos permitidos se citan a sí mismos (escapados como en JSON): ahí no cuentan.
    private bool Permitido(string archivo, string texto) =>
        string.Equals(archivo, _rutaPermitidos, StringComparison.Ordinal)
            ? _config.Permitidos.Any(p => p.Permitido.Texto.Replace("\\", "\\\\").Replace("\"", "\\\"").Contains(texto, StringComparison.Ordinal))
            : _config.Permitidos.Any(p => p.Permitido.Texto == texto && p.Archivo.IsMatch(archivo));
}
