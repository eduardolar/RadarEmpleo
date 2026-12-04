using System.Text;
using System.Text.RegularExpressions;

namespace RadarEmpleo.ComprobarDatosPersonales;

/// <summary>Un dato encontrado. <see cref="Tapado"/> nunca lleva el dato entero. Línea 0: dentro de un binario.</summary>
public sealed record Hallazgo(string Origen, int Linea, string Tipo, string Tapado)
{
    public override string ToString() => $"{Origen}:{(Linea == 0 ? "binario" : Linea)} · {Tipo} · {Tapado}";
}

/// <summary>Busca los patrones genéricos y la lista privada línea a línea, sin tocar el disco.</summary>
/// <param name="privados">Entradas de la lista privada, ya sin vacías.</param>
public sealed class Buscador(Configuracion config, IEnumerable<string> privados)
{
    public const string TipoPrivado = "lista privada";

    private const string LetrasDni = "TRWAGMYFPDXBNJZSQVHLCKE";
    private static readonly string[] DominiosReservados = ["example", "ejemplo"];
    private static readonly string[] TldReservados = ["test", "invalid", "example", "localhost"];

    private readonly string[] _privados = [.. privados.Select(Normalizar).Distinct()];

    /// <summary>Busca en un texto. <paramref name="archivo"/> es la ruta (con «/») para las excepciones.</summary>
    public IEnumerable<Hallazgo> Buscar(string archivo, string origen, string texto, bool binario) =>
        texto.Split('\n').SelectMany((linea, i) => BuscarLinea(archivo, origen, linea, binario ? 0 : i + 1));

    public IEnumerable<Hallazgo> BuscarLinea(string archivo, string origen, string linea, int numero)
    {
        archivo = archivo.Replace('\\', '/');
        foreach (var p in config.Patrones)
        {
            if (p.PermitidoEn.Any(g => g.IsMatch(archivo))) continue;
            foreach (Match m in p.Expresion.Matches(linea))
            {
                var valor = m.Groups["valor"] is { Success: true } g ? g : (Group)m;
                if (p.Ignorar.Contains(valor.Value) || !Valido(p.Patron.Validacion, m) || Permitido(archivo, m.Value)) continue;
                var tapado = m.Value[..(valor.Index - m.Index)] + Tapar(valor.Value) + m.Value[(valor.Index - m.Index + valor.Length)..];
                yield return new Hallazgo(origen, numero, p.Patron.Tipo, tapado);
            }
        }
        if (_privados.Length == 0) yield break;
        var normalizada = Normalizar(linea);
        foreach (var privado in _privados)
        {
            for (var i = normalizada.IndexOf(privado, StringComparison.Ordinal); i >= 0; i = normalizada.IndexOf(privado, i + 1, StringComparison.Ordinal))
            {
                // Solo palabras enteras: un apellido corto no puede saltar dentro de otra palabra.
                var fin = i + privado.Length;
                if (i > 0 && char.IsLetterOrDigit(normalizada[i - 1]) || fin < normalizada.Length && char.IsLetterOrDigit(normalizada[fin])) continue;
                var texto = linea.Substring(i, privado.Length);
                if (!Permitido(archivo, texto)) yield return new Hallazgo(origen, numero, TipoPrivado, Tapar(texto));
            }
        }
    }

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

    /// <summary>Minúsculas y sin tildes, letra a letra (la longitud no cambia, así se recorta el original).</summary>
    public static string Normalizar(string texto)
    {
        var letras = texto.ToCharArray();
        for (var i = 0; i < letras.Length; i++)
        {
            var c = letras[i];
            if (c > 127) c = c.ToString().Normalize(NormalizationForm.FormD)[0];
            letras[i] = char.ToLowerInvariant(c);
        }
        return new string(letras);
    }

    /// <summary>La letra de control de un DNI (8 cifras) o un NIE (X, Y o Z y 7 cifras).</summary>
    public static bool DniValido(string texto)
    {
        var limpio = texto.Replace(" ", "").Replace("-", "").ToUpperInvariant();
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
        "correo" => !DominioReservado(m.Groups["dominio"].Value),
        _ => true
    };

    // En permitidos.json, los textos permitidos se citan a sí mismos (escapados como en JSON): ahí no cuentan.
    private bool Permitido(string archivo, string texto) =>
        archivo.EndsWith("datos-personales/permitidos.json", StringComparison.OrdinalIgnoreCase)
            ? config.Permitidos.Any(p => p.Permitido.Texto.Replace("\\", "\\\\").Replace("\"", "\\\"").Contains(texto, StringComparison.Ordinal))
            : config.Permitidos.Any(p => p.Permitido.Texto == texto && p.Archivo.IsMatch(archivo));
}
