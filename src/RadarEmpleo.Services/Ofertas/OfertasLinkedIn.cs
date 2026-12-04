using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Ofertas;

/// <summary>Lo que se saca de la ficha para invitados de LinkedIn.</summary>
/// <param name="Texto">El título del puesto (si lo tiene) y la descripción, en texto plano.</param>
/// <param name="Cerrada">El aviso de oferta cerrada de LinkedIn dice que ya no se admiten solicitudes.</param>
public sealed record FichaLinkedIn(string Texto, bool Cerrada);

/// <summary>
/// La versión para invitados de una oferta de LinkedIn (<see cref="LinkedIn.UrlInvitado"/>). Pura: solo cuenta como la
/// oferta si es la respuesta de la dirección pedida y trae la descripción, que es lo único que va al prompt (con el título
/// delante), pasada a texto con <see cref="HtmlATexto"/>. Un muro de inicio de sesión, un 404, un 429 o cualquier otra
/// página no la traen, y entonces se sigue como si no hubiera versión para invitados. Está cerrada si su aviso de oferta
/// cerrada (el elemento <c>closed-job</c>, fuera del título y de la descripción) dice que ya no se admiten solicitudes;
/// esas frases solo se buscan ahí, nunca en otras webs.
/// </summary>
public static class OfertasLinkedIn
{
    public const string MotivoAbierta = "La página pública de LinkedIn se lee y no dice que la oferta esté cerrada.";
    public const string MotivoCerrada = "La página pública de LinkedIn dice que la oferta ya no admite solicitudes.";

    /// <summary>Las clases del elemento con la descripción, de la más precisa a la más general.</summary>
    private static readonly string[] ClasesDescripcion = ["show-more-less-html__markup", "description__text"];

    private const string ClaseTitulo = "top-card-layout__title";

    /// <summary>Las clases del aviso de oferta cerrada, de la más precisa a la más general.</summary>
    private static readonly string[] ClasesCerrada = ["closed-job__flavor--closed", "closed-job"];

    /// <summary>Lo que dice LinkedIn en ese aviso, en inglés y en español.</summary>
    private static readonly string[] FrasesCerrada =
        [.. new[] { "no longer accepting applications", "ya no se aceptan solicitudes", "ya no acepta solicitudes" }.Select(TextoComparable.Normalizar)];

    /// <summary>Lo que se busca hacia atrás desde la clase hasta el «&lt;» de su etiqueta: así nunca es cuadrático.</summary>
    private const int VentanaEtiqueta = 4096;

    /// <summary>
    /// El estado y el texto de la ficha de la oferta <paramref name="id"/>, o null si no es la oferta: no se ha descargado,
    /// la respuesta es de otra dirección (una redirección al inicio de sesión) o no trae la descripción.
    /// </summary>
    public static OfertaComprobada? Decidir(DescargaOferta ficha, string id)
    {
        if (!ficha.Ok || ficha.Texto is null || ficha.UrlFinal?.AbsolutePath != LinkedIn.RutaInvitado(id)
            || Leer(ficha.Texto) is not { } leida) return null;
        var pagina = ficha with { Texto = leida.Texto };
        return leida.Cerrada
            ? new(new(EstadoOferta.Cerrada, MotivoCerrada), pagina)
            : new(new(EstadoOferta.Abierta, MotivoAbierta, true), pagina);
    }

    /// <summary>El título y la descripción de la ficha, o null si no trae una descripción con texto.</summary>
    public static FichaLinkedIn? Leer(string html)
    {
        var descripcion = ClasesDescripcion.Select(c => Elemento(html, c)).FirstOrDefault(e => e is not null);
        if (descripcion is not { } d) return null;
        var texto = HtmlATexto.Convertir(html[d.Dentro]);
        if (texto.Length == 0) return null;

        var t = Elemento(html, ClaseTitulo) is { } encontrado && encontrado.Fin <= d.Inicio ? encontrado : default;
        var titulo = t.Fin > 0 ? HtmlATexto.Convertir(html[t.Dentro]) : "";
        (int, int)[] fuera = [(d.Inicio, d.Fin), (t.Inicio, t.Fin)];
        var cerrada = ClasesCerrada.Select(c => Elemento(html, c, fuera)).FirstOrDefault(e => e is not null) is { } aviso
            && FrasesCerrada.Any(TextoComparable.Normalizar(HtmlATexto.Convertir(html[aviso.Dentro])).Contains);
        return new(titulo.Length == 0 ? texto : $"{titulo}\n\n{texto}", cerrada);
    }

    /// <summary>
    /// El primer elemento con <paramref name="clase"/> entre sus clases que no empieza dentro de <paramref name="fuera"/>:
    /// dónde empieza su etiqueta, dónde acaba su cierre y lo que hay dentro. Sin cierre, hasta el final (una ficha recortada).
    /// </summary>
    /// <param name="fuera">Tramos de la página (inicio y fin) que no se miran: se saltan enteros.</param>
    private static (int Inicio, int Fin, Range Dentro)? Elemento(string html, string clase, (int Inicio, int Fin)[]? fuera = null)
    {
        for (var desde = 0; ;)
        {
            var i = html.IndexOf(clase, desde, StringComparison.Ordinal);
            if (i < 0) return null;
            desde = i + clase.Length;
            if (!Separa(html, i - 1) || !Separa(html, i + clase.Length)) continue;

            var ventana = Math.Min(i, VentanaEtiqueta);
            var apertura = html.LastIndexOf('<', i, ventana + 1);
            if (apertura < 0 || html.IndexOf('>', apertura, i - apertura) >= 0) continue;
            if (fuera?.FirstOrDefault(f => apertura >= f.Inicio && apertura < f.Fin) is { Fin: > 0 } tramo)
            {
                desde = Math.Max(desde, tramo.Fin);
                continue;
            }
            var finNombre = apertura + 1;
            while (finNombre < i && char.IsAsciiLetterOrDigit(html[finNombre])) finNombre++;
            var nombre = html[(apertura + 1)..finNombre].ToLowerInvariant();
            if (nombre.Length == 0) continue;

            var mayor = html.IndexOf('>', i);
            if (mayor < 0) return null;
            var cierre = Cierre(html, nombre, mayor + 1);
            var finCierre = cierre < 0 ? html.Length : html.IndexOf('>', cierre) is var fin and >= 0 ? fin + 1 : html.Length;
            return (apertura, finCierre, (mayor + 1)..(cierre < 0 ? html.Length : cierre));
        }
    }

    /// <summary>Dónde empieza el <c>&lt;/nombre</c> que cierra el elemento abierto antes de <paramref name="desde"/>, contando los anidados; -1 si no está.</summary>
    private static int Cierre(string html, string nombre, int desde)
    {
        var hondo = 1;
        for (var i = html.IndexOf('<', desde); i >= 0; i = html.IndexOf('<', i + 1))
        {
            var esCierre = i + 1 < html.Length && html[i + 1] == '/';
            var inicioNombre = esCierre ? i + 2 : i + 1;
            if (string.Compare(html, inicioNombre, nombre, 0, nombre.Length, StringComparison.OrdinalIgnoreCase) != 0
                || inicioNombre + nombre.Length < html.Length && char.IsAsciiLetterOrDigit(html[inicioNombre + nombre.Length]))
                continue;
            if (!esCierre) hondo++;
            else if (--hondo == 0) return i;
        }
        return -1;
    }

    /// <summary>Si el carácter de <paramref name="posicion"/> separa clases (comillas o espacio).</summary>
    private static bool Separa(string html, int posicion) =>
        posicion < 0 || posicion >= html.Length || html[posicion] is '"' or '\'' || char.IsWhiteSpace(html[posicion]);
}
