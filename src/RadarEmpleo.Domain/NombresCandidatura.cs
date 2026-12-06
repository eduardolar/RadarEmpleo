using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RadarEmpleo.Domain;

/// <summary>
/// Nombres de los archivos que la app deja en la carpeta de la semana al preparar una candidatura:
/// «CV_&lt;Persona&gt;_&lt;Stack&gt;_&lt;Empresa&gt;» y «Carta_Presentacion_&lt;Persona&gt;_&lt;Empresa&gt;», con
/// .docx y .pdf. La persona sale de la configuración (<c>Preparacion:NombreArchivos</c>), nunca del código.
/// Si alguno de los nombres ya está en la carpeta, todo el juego lleva el mismo sufijo («_2», «_3»…).
/// </summary>
public static partial class NombresCandidatura
{
    /// <summary>Campo del JSON al que se asocian los errores del stack.</summary>
    public const string CampoStack = "stack";

    /// <summary>Largo máximo del stack en el nombre.</summary>
    public const int LargoStack = 20;

    /// <summary>Largo máximo de la empresa en el nombre.</summary>
    public const int LargoEmpresa = 30;

    /// <summary>Largo máximo de la persona configurada.</summary>
    public const int LargoPersona = 60;

    /// <summary>Último sufijo que se prueba antes de rendirse («_99»).</summary>
    public const int SufijoMaximo = 99;

    /// <summary>Lo que se usa si de la empresa no queda ninguna letra ni número (un nombre solo con símbolos).</summary>
    public const string EmpresaSinNombre = "Empresa";

    /// <summary>Extensiones que lleva cada nombre del juego.</summary>
    public static readonly IReadOnlyList<string> Extensiones = [".docx", ".pdf"];

    /// <summary>Mensaje cuando falta la persona en la configuración o no tiene la forma esperada.</summary>
    public const string MensajeSinPersona =
        "Falta configurar el nombre que llevan tus CV y cartas (solo letras y números separados por «_»).";

    [GeneratedRegex(@"^[A-Za-z0-9]{1,20}$", RegexOptions.CultureInvariant)]
    private static partial Regex StackValido();

    [GeneratedRegex(@"^[A-Za-z0-9]+(?:_[A-Za-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex PersonaValida();

    [GeneratedRegex(@"[A-Za-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex Palabras();

    /// <summary>
    /// Nombres del juego (sin extensión) que no chocan con <paramref name="existentes"/> (los nombres de
    /// archivo que ya hay en la carpeta, con extensión). Mayúsculas y minúsculas cuentan igual, como en Windows.
    /// </summary>
    /// <param name="persona">El valor de <c>Preparacion:NombreArchivos</c>.</param>
    /// <param name="stack">Lo que eligió Eduardo en el diálogo («NET», «Java»…).</param>
    /// <param name="empresa">El nombre de la empresa tal como está en la ficha.</param>
    /// <param name="conCarta">¿El juego lleva carta?</param>
    /// <exception cref="ValidacionException">El stack no es válido.</exception>
    /// <exception cref="ReglaNegocioException">Falta la persona, o ya están ocupados todos los sufijos.</exception>
    public static JuegoNombres Elegir(string? persona, string? stack, string? empresa, bool conCarta, IEnumerable<string> existentes) =>
        Juego(Persona(persona), Stack(stack), Empresa(empresa), conCarta, existentes);

    /// <summary>
    /// Como <see cref="Elegir"/>, para enseñar los nombres antes de elegir el stack: sin stack (null), el CV es
    /// «CV_&lt;Persona&gt;_&lt;Empresa&gt;», sin nada de relleno en su sitio.
    /// </summary>
    /// <exception cref="ValidacionException">El stack no es null ni válido.</exception>
    /// <exception cref="ReglaNegocioException">Falta la persona, o ya están ocupados todos los sufijos.</exception>
    public static JuegoNombres Previstos(string? persona, string? stack, string? empresa, bool conCarta, IEnumerable<string> existentes) =>
        Juego(Persona(persona), stack is null ? null : Stack(stack), Empresa(empresa), conCarta, existentes);

    private static JuegoNombres Juego(string personaValida, string? stackValido, string empresaLimpia, bool conCarta, IEnumerable<string> existentes)
    {
        var conStack = stackValido is null ? "" : $"{stackValido}_";
        return ConSufijo(
            sufijo => new JuegoNombres(
                $"CV_{personaValida}_{conStack}{empresaLimpia}{sufijo}",
                conCarta ? $"Carta_Presentacion_{personaValida}_{empresaLimpia}{sufijo}" : null),
            juego => juego.Archivos(),
            existentes);
    }

    /// <summary>
    /// Nombre (sin extensión) de la guía de entrevista de la F15, «Entrevista_&lt;Persona&gt;_&lt;Empresa&gt;», con el primer
    /// sufijo («_2», «_3»…) con el que no está en <paramref name="ocupados"/> ninguno de sus archivos
    /// (<see cref="ExtensionesGuia"/>). Mayúsculas y minúsculas cuentan igual, como en Windows.
    /// </summary>
    /// <param name="ocupados">Los nombres de archivo (con extensión) que no se pueden usar.</param>
    /// <exception cref="ReglaNegocioException">Falta la persona, o ya están ocupados todos los sufijos.</exception>
    public static string Guia(string? persona, string? empresa, IEnumerable<string> ocupados)
    {
        var nombre = $"Entrevista_{Persona(persona)}_{Empresa(empresa)}";
        return ConSufijo(sufijo => nombre + sufijo, b => ExtensionesGuia.Select(e => b + e), ocupados);
    }

    /// <summary>Extensiones de la guía de entrevista: el Markdown y el PDF llevan siempre el mismo nombre.</summary>
    public static readonly IReadOnlyList<string> ExtensionesGuia = [".md", ".pdf"];

    /// <summary>Lo de <paramref name="crear"/> con el primer sufijo («», «_2»… hasta <see cref="SufijoMaximo"/>) cuyos archivos están libres.</summary>
    private static T ConSufijo<T>(Func<string, T> crear, Func<T, IEnumerable<string>> archivos, IEnumerable<string> existentes)
    {
        var ocupados = new HashSet<string>(existentes, StringComparer.OrdinalIgnoreCase);
        for (var n = 1; n <= SufijoMaximo; n++)
        {
            var candidato = crear(n == 1 ? "" : $"_{n.ToString(CultureInfo.InvariantCulture)}");
            if (!archivos(candidato).Any(ocupados.Contains)) return candidato;
        }
        throw new ReglaNegocioException(
            $"Ya hay {SufijoMaximo} versiones de esta candidatura en la carpeta de la semana. Aparta alguna y vuelve a intentarlo.");
    }

    /// <summary>La persona configurada, comprobada: letras y números ASCII separados por «_».</summary>
    /// <exception cref="ReglaNegocioException">Falta o no tiene esa forma.</exception>
    public static string Persona(string? configurada)
    {
        var persona = configurada?.Trim() ?? "";
        if (persona.Length > LargoPersona || !PersonaValida().IsMatch(persona))
            throw new ReglaNegocioException(MensajeSinPersona);
        return persona;
    }

    /// <summary>El stack tal cual, si cumple <c>[A-Za-z0-9]{1,20}</c>.</summary>
    /// <exception cref="ValidacionException">No lo cumple.</exception>
    public static string Stack(string? stack)
    {
        if (stack is null || !StackValido().IsMatch(stack))
            throw new ValidacionException(
                $"El stack solo puede llevar letras sin tildes y números, sin espacios ni símbolos, y como mucho {LargoStack} (por ejemplo, «NET»).",
                CampoStack);
        return stack;
    }

    /// <summary>
    /// La empresa en PascalCase, sin tildes, símbolos ni forma jurídica final, y como mucho
    /// <see cref="LargoEmpresa"/> caracteres: «Telefónica Tech, S.A.U.» → «TelefonicaTech». Cada palabra
    /// empieza en mayúscula y conserva el resto como viene («NovaIT» sigue siendo «NovaIT»). Si no queda
    /// nada, <see cref="EmpresaSinNombre"/>.
    /// </summary>
    public static string Empresa(string? nombre)
    {
        var palabras = PalabrasAscii(nombre);
        // La forma jurídica se quita con las reglas de NombresEmpresa: sus palabras son el principio de las del
        // nombre (solo pasa a minúsculas y recorta el final), así que basta con quedarse con tantas como deja.
        var sinForma = PalabrasAscii(NombresEmpresa.Normalizar(nombre)).Count;
        if (sinForma > 0 && sinForma < palabras.Count)
            palabras = palabras.Take(sinForma).ToList();

        var texto = string.Concat(palabras.Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
        if (texto.Length == 0) return EmpresaSinNombre;
        return texto.Length <= LargoEmpresa ? texto : texto[..LargoEmpresa];
    }

    /// <summary>
    /// La carta que va con un CV (<c>CV_&lt;Persona&gt;_&lt;Stack&gt;_&lt;Empresa&gt;[_n].docx</c>): de
    /// <paramref name="nombres"/> (los archivos de su misma carpeta), la <c>Carta_Presentacion_&lt;Persona&gt;_&lt;Empresa&gt;[_n].docx</c>,
    /// es decir, la que tiene las mismas palabras que el CV quitando el stack. Mayúsculas y minúsculas cuentan igual. Ante
    /// la duda, null: no emparejar es mejor que emparejar mal.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>Sin la persona (o con un CV que no empieza por ella), el stack es una sola palabra que no sea la primera, como
    /// en los nombres que pone la app.</item>
    /// <item>Con la persona, el stack empieza justo después de ella y puede tener varias palabras («Java_Angular»), pero no
    /// llega al final y no puede partir una empresa conocida: en «CV_Ana_NET_Grupo_Acme», si «Grupo Acme» es una de
    /// <paramref name="empresas"/>, la carta de «Acme» no es la suya.</item>
    /// <item>Si vale más de una carta, ninguna.</item>
    /// </list>
    /// </remarks>
    /// <param name="persona">El valor de <c>Preparacion:NombreArchivos</c>; null (o uno que no vale) si no se sabe.</param>
    /// <param name="empresas">Los nombres de las empresas de la app.</param>
    public static string? CartaDe(string nombreCv, IEnumerable<string> nombres, string? persona = null, IEnumerable<string>? empresas = null)
    {
        const string PrefijoCv = "CV_", PrefijoCarta = "Carta_Presentacion_", Docx = ".docx";
        static string[]? PalabrasDe(string nombre, string prefijo) =>
            nombre.StartsWith(prefijo, StringComparison.OrdinalIgnoreCase) && nombre.EndsWith(Docx, StringComparison.OrdinalIgnoreCase)
                ? nombre[prefijo.Length..^Docx.Length].Split('_')
                : null;

        if (PalabrasDe(nombreCv, PrefijoCv) is not { Length: >= 2 } cv) return null;
        var dePersona = persona?.Trim() is { Length: > 0 and <= LargoPersona } texto && PersonaValida().IsMatch(texto) ? texto.Split('_') : null;
        int? inicio = dePersona is not null && cv.Length > dePersona.Length + 1
            && cv.Take(dePersona.Length).SequenceEqual(dePersona, StringComparer.OrdinalIgnoreCase)
            ? dePersona.Length
            : null;
        var conocidas = (empresas ?? []).Select(Empresa).Where(e => e != EmpresaSinNombre).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidatas = nombres
            .Where(n => PalabrasDe(n, PrefijoCarta) is { } carta && SinStack(cv, carta, inicio, conocidas))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return candidatas is [var unica] ? unica : null;
    }

    /// <summary>¿<paramref name="carta"/> son las palabras de <paramref name="cv"/> sin el stack (<see cref="CartaDe"/>)?</summary>
    /// <param name="inicio">Dónde empieza el stack (justo después de la persona); null si no se sabe.</param>
    private static bool SinStack(string[] cv, string[] carta, int? inicio, IReadOnlySet<string> conocidas)
    {
        var quitadas = cv.Length - carta.Length;
        if (quitadas < 1 || (inicio is null && quitadas > 1)) return false;
        var desdes = inicio is { } fijo ? [fijo] : Enumerable.Range(1, cv.Length - 1);
        foreach (var desde in desdes)
        {
            var hasta = desde + quitadas;
            if (hasta > cv.Length || (quitadas > 1 && hasta == cv.Length)) continue;
            if (!cv.Take(desde).Concat(cv.Skip(hasta)).SequenceEqual(carta, StringComparer.OrdinalIgnoreCase)) continue;
            // Lo que queda detrás de un corte dentro del stack, ¿es una empresa conocida (con su sufijo «_n» o sin él)?
            var parteEmpresa = Enumerable.Range(desde + 1, quitadas - 1).Any(corte =>
                conocidas.Contains(string.Concat(cv[corte..])) || (cv.Length - corte > 1 && conocidas.Contains(string.Concat(cv[corte..^1]))));
            if (!parteEmpresa) return true;
        }
        return false;
    }

    /// <summary>
    /// La empresa de un CV con el nombre que pone la app (<c>CV_&lt;Persona&gt;_&lt;Stack&gt;_&lt;Empresa&gt;[_n].docx</c>, o
    /// .pdf), con sus palabras separadas donde empieza una mayúscula: «CV_Ana_NET_TelefonicaTech_2.docx» → «Telefonica Tech».
    /// Hace falta la persona configurada, porque puede llevar «_». Null si el nombre no tiene esa forma o la persona no vale.
    /// </summary>
    /// <param name="nombreArchivo">El nombre del archivo, sin carpeta.</param>
    /// <param name="persona">El valor de <c>Preparacion:NombreArchivos</c>.</param>
    public static string? EmpresaDeCv(string nombreArchivo, string? persona)
    {
        string personaValida;
        try
        {
            personaValida = Persona(persona);
        }
        catch (ReglaNegocioException)
        {
            return null;
        }
        var prefijo = $"CV_{personaValida}_";
        var extension = Path.GetExtension(nombreArchivo);
        if (!nombreArchivo.StartsWith(prefijo, StringComparison.OrdinalIgnoreCase)
            || !Extensiones.Contains(extension, StringComparer.OrdinalIgnoreCase))
            return null;

        // «<Stack>_<Empresa>» o «<Stack>_<Empresa>_<n>», con n de 2 a SufijoMaximo.
        var partes = nombreArchivo[prefijo.Length..^extension.Length].Split('_');
        if (partes.Length == 3 && partes[2] is [>= '1' and <= '9', ..]
            && int.TryParse(partes[2], NumberStyles.None, CultureInfo.InvariantCulture, out var sufijo) && sufijo is >= 2 and <= SufijoMaximo)
            partes = partes[..2];
        if (partes.Length != 2 || !StackValido().IsMatch(partes[0]) || partes[1].Length == 0 || !partes[1].All(char.IsAsciiLetterOrDigit))
            return null;
        return InicioDePalabra().Replace(partes[1], " ");
    }

    // Donde empieza una palabra en PascalCase: delante de la «T» de «TelefonicaTech» y de la «S» de «ACMESoft».
    [GeneratedRegex(@"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", RegexOptions.CultureInvariant)]
    private static partial Regex InicioDePalabra();

    /// <summary>Palabras de letras y números ASCII, sin tildes («ñ» pasa a «n»).</summary>
    private static List<string> PalabrasAscii(string? texto)
    {
        var descompuesto = (texto ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(descompuesto.Length);
        foreach (var c in descompuesto)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        }
        return Palabras().Matches(sb.ToString()).Select(m => m.Value).ToList();
    }
}

/// <summary>Nombres (sin extensión) de un juego de candidatura: el CV y, si la lleva, la carta.</summary>
public sealed record JuegoNombres(string Cv, string? Carta)
{
    /// <summary>Nombre base del documento de ese tipo (solo CV o carta).</summary>
    /// <exception cref="ArgumentException">Otro tipo, o una carta en un juego sin carta.</exception>
    public string Base(TipoDocumento tipo) => tipo switch
    {
        TipoDocumento.CV => Cv,
        TipoDocumento.Carta => Carta ?? throw new ArgumentException("Este juego no lleva carta.", nameof(tipo)),
        _ => throw new ArgumentException("Una candidatura solo lleva CV y carta.", nameof(tipo)),
    };

    /// <summary>Todos los nombres de archivo del juego, con cada extensión de <see cref="NombresCandidatura.Extensiones"/>.</summary>
    public IEnumerable<string> Archivos() =>
        new[] { Cv, Carta }.OfType<string>().SelectMany(b => NombresCandidatura.Extensiones.Select(e => b + e));
}
