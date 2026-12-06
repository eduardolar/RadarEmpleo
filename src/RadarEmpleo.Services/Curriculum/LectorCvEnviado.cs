using RadarEmpleo.Domain;
using RadarEmpleo.Services.Documentos;

namespace RadarEmpleo.Services.Curriculum;

/// <summary>El CV y la carta vigentes de una candidatura y su texto (null si no se ha podido sacar).</summary>
public sealed record DocumentosEnviados(Documento? Cv, string? TextoCv, Documento? Carta, string? TextoCarta);

/// <summary>
/// Saca el texto del CV y de la carta que se enviaron en una candidatura (F15, «Preparar la entrevista»), vengan de una
/// preparación de la app o se vincularan a mano o con <c>/empleo</c>: el documento vigente de cada tipo; si es un
/// <c>.docx</c>, su texto, y si es un <c>.pdf</c>, el del <c>.docx</c> con el mismo nombre en la misma carpeta. Todo con
/// <see cref="RutaSegura"/>, solo para leer y sin bloquear a Word. Nunca escribe nada.
/// </summary>
public sealed class LectorCvEnviado(RutasCurriculum rutas)
{
    /// <summary>
    /// El CV y la carta vigentes de <paramref name="documentos"/> (los de una candidatura) y su texto. Si hay más de uno
    /// vigente del mismo tipo, el último dado de alta.
    /// </summary>
    public DocumentosEnviados Leer(IEnumerable<Documento> documentos)
    {
        var lista = documentos.ToList();
        var cv = Vigente(lista, TipoDocumento.CV);
        var carta = Vigente(lista, TipoDocumento.Carta);
        return new DocumentosEnviados(cv, Texto(cv), carta, Texto(carta));
    }

    /// <summary>El texto del documento (o del <c>.docx</c> de al lado si es un PDF), o null si no se puede sacar.</summary>
    public string? Texto(Documento? documento)
    {
        if (documento is null || !rutas.HayCarpeta) return null;
        var ruta = documento.RutaRelativa.Replace('\\', '/');
        var extension = Path.GetExtension(ruta);
        if (!ReglasDocumento.EsExtensionPermitida(ruta)) return null;
        var docx = ruta[..^extension.Length] + ".docx";
        var barra = ruta.LastIndexOf('/');
        return TextoDocx(rutas.Carpeta!, docx, barra < 0 ? "" : ruta[..barra]);
    }

    /// <summary>
    /// El texto sin formato (<see cref="LecturaDocx.TextoPlano"/>) del <c>.docx</c> de <paramref name="rutaDocx"/> (relativa a
    /// <paramref name="raiz"/>), que tiene que estar justo en <paramref name="carpeta"/> (relativa, con «/»; vacía es la raíz),
    /// también después de abrirlo (<see cref="RutaSegura.ComprobarAbierto"/>). Null si no está, no se puede leer, no es apto
    /// o lleva caracteres que no se ven (<see cref="Textos.PrimerInvisibleSalvoEmoji"/>): con ellos se esconden instrucciones
    /// para Claude, y la persona copiaría el texto sin verlas.
    /// </summary>
    public static string? TextoDocx(string raiz, string rutaDocx, string carpeta)
    {
        try
        {
            var ruta = RutaSegura.Resolver(raiz, rutaDocx);
            if (!EnLaCarpeta(RutaSegura.Relativa(raiz, ruta), carpeta)) return null;
            using var archivo = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (!EnLaCarpeta(RutaSegura.ComprobarAbierto(raiz, archivo), carpeta)) return null;
            var lectura = LectorDocx.Tramos(archivo);
            return lectura.Apto && lectura.TextoPlano() is { Length: > 0 } texto && Textos.PrimerInvisibleSalvoEmoji(texto) is null
                ? texto
                : null;
        }
        catch (Exception error) when (error is ValidacionException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>¿<paramref name="relativa"/> es un <c>.docx</c> justo dentro de <paramref name="carpeta"/>, sin subcarpetas?</summary>
    private static bool EnLaCarpeta(string relativa, string carpeta)
    {
        var barra = relativa.LastIndexOf('/');
        var suya = barra < 0 ? "" : relativa[..barra];
        return RutaSegura.Comparador.Equals(suya, carpeta) && relativa.EndsWith(".docx", StringComparison.OrdinalIgnoreCase);
    }

    private static Documento? Vigente(List<Documento> documentos, TipoDocumento tipo) =>
        documentos.Where(d => d.Tipo == tipo && d.Vigente).OrderBy(d => d.FechaAlta).ThenBy(d => d.Id).LastOrDefault();
}
