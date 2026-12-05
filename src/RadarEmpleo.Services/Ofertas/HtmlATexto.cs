using System.Net;
using System.Text;
using RadarEmpleo.Services.Agentes;

namespace RadarEmpleo.Services.Ofertas;

/// <summary>
/// Pasa la página de una oferta a texto plano para el prompt: sin scripts, estilos, plantillas, SVG ni comentarios;
/// con un salto por cada bloque (párrafo, título, fila, elemento de lista…), las entidades decodificadas, sin caracteres
/// invisibles ni de control y los espacios normalizados. Puro y de una sola pasada, sin expresiones regulares: una página
/// de 2 MB hecha a mala idea no puede dejarlo pensando. Las comillas de los atributos se respetan (un
/// <c>&lt;a title='&lt;script&gt;'&gt;</c> no abre nada).
/// <para>
/// Lo que la propia etiqueta dice que está oculto se quita con su contenido: el atributo <c>hidden</c> y un
/// <c>style</c> con <c>display:none</c> o <c>visibility:hidden</c>. <c>aria-hidden="true"</c> no cuenta: solo lo esconde
/// a los lectores de pantalla y suele ser texto que sí se ve. Es lo barato, no un navegador: no interpreta las hojas de
/// estilo ni las clases, así que un texto oculto de otra forma (una clase, letra de tamaño 0, fuera de la pantalla)
/// sigue pasando; por eso el texto va al prompt como DATOS. Si la etiqueta oculta no tiene su cierre, no se quita nada
/// (mejor que pase que comerse la oferta), y <c>html</c> y <c>body</c> no se quitan nunca. Buscar los cierres tiene un
/// tope (<see cref="MaximoOcultosSinCierre"/> y <see cref="VecesPaginaBuscandoOcultos"/>): pasado, el resto pasa como texto.
/// </para>
/// </summary>
public static class HtmlATexto
{
    // Lo que no es texto: se quita con su contenido. Sin cierre, hasta el final (un script sin cerrar no cuela su código).
    private static readonly HashSet<string> SinContenido = ["script", "style", "noscript", "template", "svg", "iframe", "object"];

    // Sin contenido que quitar: no tienen cierre.
    private static readonly HashSet<string> Vacios =
        ["area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr"];

    /// <summary>
    /// Etiquetas ocultas sin cierre que se aguantan: cada una recorre lo que queda de página para nada, y con miles
    /// sería cuadrático. Pasado el tope ya no se mira si algo está oculto.
    /// </summary>
    public const int MaximoOcultosSinCierre = 20;

    /// <summary>
    /// Cuánto se puede recorrer en total buscando dónde acaban los ocultos, en veces el tamaño de la página (más un
    /// suelo para las pequeñas). Los que sí cierran también cuentan: miles de <c>&lt;div hidden&gt;</c> con un solo
    /// <c>&lt;/div&gt;</c> al final cierran todos y cada uno recorrería la página entera. Pasado el tope, como con
    /// <see cref="MaximoOcultosSinCierre"/>, ya no se mira si algo está oculto y el resto pasa como texto.
    /// </summary>
    public const int VecesPaginaBuscandoOcultos = 2;

    private const int SueloBuscandoOcultos = 64 * 1024;

    private static readonly HashSet<string> Bloques =
    [
        "p", "div", "br", "hr", "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "tr", "table", "section", "article", "header",
        "footer", "main", "nav", "aside", "blockquote", "pre", "dl", "dt", "dd", "form", "fieldset"
    ];

    /// <summary>El texto de la página, con el título (si lo tiene) en la primera línea.</summary>
    public static string Convertir(string html)
    {
        var salida = new StringBuilder(html.Length);
        var cierres = new Dictionary<string, int>();
        var titulo = "";
        var ocultosSinCierre = 0;
        var presupuestoOcultos = (long)VecesPaginaBuscandoOcultos * html.Length + SueloBuscandoOcultos;
        var i = 0;
        while (i < html.Length)
        {
            var menor = html.IndexOf('<', i);
            if (menor < 0)
            {
                salida.Append(html, i, html.Length - i);
                break;
            }
            salida.Append(html, i, menor - i);
            if (string.CompareOrdinal(html, menor, "<!--", 0, 4) == 0)
            {
                var finComentario = html.IndexOf("-->", menor + 4, StringComparison.Ordinal);
                i = finComentario < 0 ? html.Length : finComentario + 3;
                salida.Append(' ');
                continue;
            }
            if (LeerEtiqueta(html, menor) is not { } etiqueta)
            {
                // Un «<» que no abre etiqueta («a < b») es texto.
                salida.Append('<');
                i = menor + 1;
                continue;
            }
            var (nombre, cierre, fin, atributos) = etiqueta;
            i = fin;
            if (!cierre && (SinContenido.Contains(nombre) || nombre == "title"))
            {
                var inicioCierre = BuscarCierre(html, nombre, i, cierres);
                // Un <title> sin cerrar no se come la página: su texto se queda como texto.
                if (nombre == "title" && inicioCierre < 0) continue;
                if (nombre == "title" && titulo.Length == 0) titulo = html[i..inicioCierre];
                var finCierre = inicioCierre < 0 ? -1 : html.IndexOf('>', inicioCierre);
                i = finCierre < 0 ? html.Length : finCierre + 1;
                salida.Append(' ');
                continue;
            }
            if (!cierre && ocultosSinCierre < MaximoOcultosSinCierre && presupuestoOcultos > 0 && nombre is not ("!" or "html" or "body")
                && !Vacios.Contains(nombre) && EstaOculta(html, atributos, fin))
            {
                var finOculto = FinDelOculto(html, nombre, fin, cierres, ref presupuestoOcultos);
                if (finOculto >= 0)
                {
                    i = finOculto;
                    salida.Append(Bloques.Contains(nombre) ? '\n' : ' ');
                    continue;
                }
                ocultosSinCierre++;
            }
            salida.Append(!cierre && nombre == "li" ? "\n- " : Bloques.Contains(nombre) ? "\n" : cierre && nombre is "td" or "th" ? " · " : " ");
        }

        var texto = NormalizarEspacios(WebUtility.HtmlDecode(salida.ToString()));
        titulo = NormalizarEspacios(WebUtility.HtmlDecode(titulo));
        if (titulo.Length == 0 || texto.StartsWith(titulo, StringComparison.Ordinal)) return texto;
        return texto.Length == 0 ? titulo : $"{titulo}\n\n{texto}";
    }

    /// <summary>
    /// Sin invisibles ni controles (los de <see cref="PlantillaPrompt"/>), espacios seguidos en uno, cada línea sin espacios
    /// a los lados y como mucho una línea en blanco seguida. De una pasada.
    /// </summary>
    public static string NormalizarEspacios(string texto)
    {
        var limpio = PlantillaPrompt.QuitarInvisibles(texto.ReplaceLineEndings("\n"));
        var salida = new StringBuilder(limpio.Length);
        var espacio = false;
        var saltos = 0;
        foreach (var c in limpio)
        {
            if (c == '\n')
            {
                saltos++;
                espacio = false;
            }
            else if (char.IsWhiteSpace(c))
            {
                espacio = true;
            }
            else
            {
                if (salida.Length > 0)
                {
                    if (saltos > 0) salida.Append('\n', Math.Min(saltos, 2));
                    else if (espacio) salida.Append(' ');
                }
                saltos = 0;
                espacio = false;
                salida.Append(c);
            }
        }
        return salida.ToString();
    }

    /// <summary>
    /// La etiqueta que empieza en <paramref name="inicio"/> (un «&lt;»): su nombre en minúsculas, si es de cierre y dónde
    /// acaba (tras el «&gt;», o al final si no lo tiene). Las comillas tras un «=» van hasta su pareja (sin pareja, hasta el
    /// siguiente «&gt;»). Null si no es etiqueta.
    /// </summary>
    private static (string Nombre, bool Cierre, int Fin, int Atributos)? LeerEtiqueta(string html, int inicio)
    {
        var j = inicio + 1;
        var cierre = j < html.Length && html[j] == '/';
        if (cierre) j++;
        if (j >= html.Length) return null;
        string nombre;
        if (html[j] is '!' or '?')
        {
            nombre = "!";
        }
        else
        {
            if (!char.IsAsciiLetter(html[j])) return null;
            var finNombre = j;
            while (finNombre < html.Length && (char.IsAsciiLetterOrDigit(html[finNombre]) || html[finNombre] == '-')) finNombre++;
            nombre = html[j..finNombre].ToLowerInvariant();
            j = finNombre;
        }

        var anterior = ' ';
        for (var k = j; k < html.Length; k++)
        {
            var c = html[k];
            if (c == '>') return (nombre, cierre, k + 1, j);
            if (c is '"' or '\'' && anterior == '=')
            {
                var pareja = html.IndexOf(c, k + 1);
                if (pareja < 0)
                {
                    // Una comilla sin cerrar no se come el resto de la página: la etiqueta acaba en el siguiente «>».
                    var mayor = html.IndexOf('>', k + 1);
                    return (nombre, cierre, mayor < 0 ? html.Length : mayor + 1, j);
                }
                k = pareja;
                anterior = c;
                continue;
            }
            if (!char.IsWhiteSpace(c)) anterior = c;
        }
        return (nombre, cierre, html.Length, j);
    }

    /// <summary>
    /// ¿Los atributos de la etiqueta (de <paramref name="desde"/> a <paramref name="fin"/>) dicen que está oculta?
    /// <c>hidden</c> con cualquier valor o un <c>style</c> con <c>display:none</c> o <c>visibility:hidden</c> (sin mirar
    /// espacios ni mayúsculas). Un «display:none» en otro atributo no cuenta, y <c>aria-hidden</c> tampoco.
    /// </summary>
    private static bool EstaOculta(string html, int desde, int fin)
    {
        var k = desde;
        while (k < fin)
        {
            while (k < fin && (char.IsWhiteSpace(html[k]) || html[k] is '/' or '>')) k++;
            var inicioNombre = k;
            while (k < fin && !char.IsWhiteSpace(html[k]) && html[k] is not ('=' or '>' or '/')) k++;
            if (k == inicioNombre)
            {
                // Un «=» suelto: se salta para no quedarse parado.
                k++;
                continue;
            }
            var nombre = html.AsSpan(inicioNombre, k - inicioNombre);
            while (k < fin && char.IsWhiteSpace(html[k])) k++;
            var valor = ReadOnlySpan<char>.Empty;
            if (k < fin && html[k] == '=')
            {
                k++;
                while (k < fin && char.IsWhiteSpace(html[k])) k++;
                var inicioValor = k;
                if (k < fin && html[k] is '"' or '\'')
                {
                    var pareja = html.IndexOf(html[k], k + 1, fin - k - 1);
                    inicioValor = k + 1;
                    k = pareja < 0 ? fin : pareja;
                    valor = html.AsSpan(inicioValor, k - inicioValor);
                    k++;
                }
                else
                {
                    while (k < fin && !char.IsWhiteSpace(html[k]) && html[k] != '>') k++;
                    valor = html.AsSpan(inicioValor, k - inicioValor);
                }
            }

            if (nombre.Equals("hidden", StringComparison.OrdinalIgnoreCase)) return true;
            if (nombre.Equals("style", StringComparison.OrdinalIgnoreCase) && EstiloOculto(valor)) return true;
        }
        return false;
    }

    private static bool EstiloOculto(ReadOnlySpan<char> estilo)
    {
        var junto = new StringBuilder(estilo.Length);
        foreach (var c in estilo)
        {
            if (!char.IsWhiteSpace(c)) junto.Append(char.ToLowerInvariant(c));
        }
        var texto = WebUtility.HtmlDecode(junto.ToString());
        return texto.Contains("display:none", StringComparison.Ordinal) || texto.Contains("visibility:hidden", StringComparison.Ordinal);
    }

    /// <summary>
    /// Dónde acaba el elemento oculto <paramref name="nombre"/> abierto antes de <paramref name="desde"/>: tras su
    /// cierre, contando los del mismo nombre que se abran dentro. Lo que no es texto (un script con un «&lt;/div&gt;»
    /// escrito dentro) se salta entero. -1 si no tiene cierre o si para encontrarlo hay que recorrer más de lo que queda
    /// de <paramref name="presupuesto"/>, al que se resta lo recorrido (y se queda a 0 o menos si no llega).
    /// </summary>
    private static int FinDelOculto(string html, string nombre, int desde, Dictionary<string, int> cierres, ref long presupuesto)
    {
        // Sin ningún «</nombre» por delante no puede cerrar: no hace falta recorrer nada.
        if (BuscarCierre(html, nombre, desde, cierres) < 0) return -1;
        var (fin, hasta) = RecorrerHastaElCierre(html, nombre, desde, cierres, desde + presupuesto);
        presupuesto -= hasta - desde;
        return fin;
    }

    /// <summary>
    /// <see cref="FinDelOculto"/> sin el presupuesto: el fin (o -1) y hasta dónde ha recorrido. Deja de buscar en cuanto
    /// pasa de <paramref name="limite"/>.
    /// </summary>
    private static (int Fin, int Hasta) RecorrerHastaElCierre(string html, string nombre, int desde, Dictionary<string, int> cierres, long limite)
    {
        var hondo = 1;
        var i = desde;
        while (true)
        {
            if (i > limite) return (-1, i);
            var menor = html.IndexOf('<', i);
            if (menor < 0) return (-1, html.Length);
            if (string.CompareOrdinal(html, menor, "<!--", 0, 4) == 0)
            {
                var finComentario = html.IndexOf("-->", menor + 4, StringComparison.Ordinal);
                if (finComentario < 0) return (-1, html.Length);
                i = finComentario + 3;
                continue;
            }
            if (LeerEtiqueta(html, menor) is not { } etiqueta)
            {
                i = menor + 1;
                continue;
            }
            i = etiqueta.Fin;
            if (!etiqueta.Cierre && SinContenido.Contains(etiqueta.Nombre))
            {
                var inicioCierre = BuscarCierre(html, etiqueta.Nombre, i, cierres);
                var finCierre = inicioCierre < 0 ? -1 : html.IndexOf('>', inicioCierre);
                if (finCierre < 0) return (-1, html.Length);
                i = finCierre + 1;
                continue;
            }
            if (etiqueta.Nombre != nombre) continue;
            if (!etiqueta.Cierre) hondo++;
            else if (--hondo == 0) return (i, i);
        }
    }

    /// <summary>
    /// Dónde empieza el siguiente <c>&lt;/nombre</c> desde <paramref name="desde"/>, o -1. Recuerda lo ya buscado: mil
    /// aperturas sin cierre no hacen mil búsquedas hasta el final.
    /// </summary>
    private static int BuscarCierre(string html, string nombre, int desde, Dictionary<string, int> cierres)
    {
        if (cierres.TryGetValue(nombre, out var previo) && (previo < 0 || previo >= desde)) return previo;
        var encontrado = html.IndexOf("</" + nombre, desde, StringComparison.OrdinalIgnoreCase);
        cierres[nombre] = encontrado;
        return encontrado;
    }
}
