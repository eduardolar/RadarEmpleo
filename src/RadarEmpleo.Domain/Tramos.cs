using System.Text.RegularExpressions;

namespace RadarEmpleo.Domain;

/// <summary>
/// Un trozo de texto de un .docx con un mismo formato: runs seguidos de un párrafo. Es la unidad que Claude puede
/// reescribir al preparar una candidatura (F8): propone un texto nuevo por <see cref="Id"/> y la app lo escribe.
/// </summary>
/// <param name="Id">Identificador estable dentro del documento: «p12.t2» es el segundo tramo del párrafo 12.</param>
/// <param name="Texto">Texto visible; los saltos de línea dentro del párrafo son «\n» y los tabuladores «\t».</param>
/// <param name="Fijo">No se puede cambiar: lleva un dato que no se inventa (<see cref="ReglasTramo.EsFijo"/>) o es un campo de Word.</param>
/// <param name="Documento">De qué documento es: <see cref="TipoDocumento.CV"/> o <see cref="TipoDocumento.Carta"/>.</param>
public sealed record Tramo(string Id, string Texto, bool Fijo, TipoDocumento Documento = TipoDocumento.CV);

/// <summary>Por qué un texto de un .docx no se ve al abrirlo o al imprimirlo, aunque esté en el archivo.</summary>
public enum MotivoOculto
{
    /// <summary>Marcado como oculto en Word (<c>w:vanish</c> o <c>w:specVanish</c>).</summary>
    MarcadoOculto,
    /// <summary>Letra del mismo color que el fondo (blanco sobre blanco, por ejemplo).</summary>
    ColorDelFondo,
    /// <summary>Letra de menos de 4 puntos.</summary>
    LetraDiminuta,
    CuadroTexto,
    Comentario,
    NotaAlPie,
    NotaAlFinal,
    Encabezado,
    PiePagina,
    /// <summary>Texto borrado con el control de cambios y sin aceptar: sigue en el archivo.</summary>
    Borrado
}

/// <summary>Texto de un .docx que no va en el cuerpo visible. Nunca se manda a Claude; se enseña a Eduardo.</summary>
/// <param name="Id">Id del tramo si está en el cuerpo; null si viene de otra parte (comentarios, encabezados…).</param>
public sealed record TramoOculto(MotivoOculto Motivo, string Texto, string? Id);

/// <summary>Lo que se saca de un .docx: lo que se puede mandar a Claude y lo que no.</summary>
/// <param name="Tramos">Tramos visibles del cuerpo, en orden.</param>
/// <param name="TramosOcultos">Texto que no se ve o que está fuera del cuerpo. No se manda a Claude.</param>
/// <param name="MotivoNoApto">Si no es null, el documento no sirve como CV de partida, y dice por qué.</param>
public sealed record LecturaDocx(
    IReadOnlyList<Tramo> Tramos,
    IReadOnlyList<TramoOculto> TramosOcultos,
    string? MotivoNoApto)
{
    /// <summary>Largo máximo de cada texto oculto dentro del aviso.</summary>
    public const int LargoCitaAviso = 80;

    /// <summary>Textos ocultos que caben en el aviso; del resto solo se dice cuántos son.</summary>
    public const int CitasAviso = 3;

    public bool Apto => MotivoNoApto is null;

    /// <summary>
    /// Aviso para enseñar a Eduardo si el documento lleva texto que no se ve («Tu CV tiene texto oculto: …»), o null.
    /// Cita los primeros textos, recortados y en una línea.
    /// </summary>
    public string? AvisoTextoOculto
    {
        get
        {
            if (TramosOcultos.Count == 0) return null;
            var citas = TramosOcultos.Take(CitasAviso).Select(o => $"«{Recortar(o.Texto)}» ({Nombre(o.Motivo)})");
            var resto = TramosOcultos.Count - CitasAviso;
            var cola = resto > 0 ? $" y {resto} más" : "";
            return $"Tu CV tiene texto oculto: {string.Join("; ", citas)}{cola}. No se manda a Claude; revísalo en Word.";
        }
    }

    private static string Recortar(string texto)
    {
        var linea = string.Join(' ', texto.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return linea.Length <= LargoCitaAviso ? linea : linea[..LargoCitaAviso] + "…";
    }

    private static string Nombre(MotivoOculto motivo) => motivo switch
    {
        MotivoOculto.MarcadoOculto => "marcado como oculto",
        MotivoOculto.ColorDelFondo => "del color del fondo",
        MotivoOculto.LetraDiminuta => "letra de menos de 4 puntos",
        MotivoOculto.CuadroTexto => "en un cuadro de texto",
        MotivoOculto.Comentario => "en un comentario",
        MotivoOculto.NotaAlPie => "en una nota al pie",
        MotivoOculto.NotaAlFinal => "en una nota al final",
        MotivoOculto.Encabezado => "en el encabezado",
        MotivoOculto.PiePagina => "en el pie de página",
        MotivoOculto.Borrado => "borrado con el control de cambios",
        _ => "oculto"
    };
}

/// <summary>Un texto nuevo para un tramo (<see cref="Tramo.Id"/>).</summary>
public sealed record CambioTramo(string Tramo, string Texto);

/// <summary>Reglas puras sobre los tramos de un documento.</summary>
public static partial class ReglasTramo
{
    /// <summary>
    /// ¿Lleva el texto un dato que no se puede inventar ni retocar? Un año (1900–2099), un nivel de idioma (A1–C2,
    /// «bilingüe», «fluido»), un correo, un teléfono o una dirección web. Un tramo así se manda a Claude para que lo
    /// lea, pero no lo puede cambiar.
    /// </summary>
    public static bool EsFijo(string? texto) =>
        !string.IsNullOrEmpty(texto) &&
        (Anio().IsMatch(texto) || NivelIdioma().IsMatch(texto) || PalabraNivel().IsMatch(texto) ||
         Correo().IsMatch(texto) || Telefono().IsMatch(texto) || Url().IsMatch(texto));

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(19|20)\d{2}(?![\p{L}\p{N}])", RegexOptions.CultureInvariant)]
    private static partial Regex Anio();

    // En mayúsculas, como se escriben: «a2» o «c1» dentro de una palabra no son un nivel.
    [GeneratedRegex(@"(?<![\p{L}\p{N}])[ABC][12](?![\p{L}\p{N}])", RegexOptions.CultureInvariant)]
    private static partial Regex NivelIdioma();

    [GeneratedRegex(@"(?<!\p{L})(biling[uü]es?|fluid[oa]s?)(?!\p{L})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PalabraNivel();

    [GeneratedRegex(@"[^\s@]+@[^\s@]+\.[^\s@]+", RegexOptions.CultureInvariant)]
    private static partial Regex Correo();

    // Nueve cifras o más, juntas o separadas por espacios, puntos, guiones o paréntesis, con o sin «+34».
    [GeneratedRegex(@"(?<![\p{L}\p{N}])\+?\d(?:[ .\-()]{0,2}\d){8,}(?!\p{L})", RegexOptions.CultureInvariant)]
    private static partial Regex Telefono();

    // Con «http», con «www.» o un dominio suelto («linkedin.com/in/…», «midominio.es»). «.net» y «.io» solo cuentan con
    // una ruta detrás, y «ASP.NET» nunca: son nombres de tecnologías que un CV repite mucho.
    [GeneratedRegex(@"https?://|www\.|(?<![\p{L}\p{N}@.])(?!asp\.net)[a-z0-9-]+(\.[a-z0-9-]+)*\.((com|es|org|eu|dev|me|app|cat)(?![\p{L}\p{N}])|(net|io)/[\w~])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Url();
}
