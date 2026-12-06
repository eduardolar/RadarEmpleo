using System.Text;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Curriculum;

/// <summary>Lo que ha dejado <see cref="EscritorGuiaEntrevista"/>: rutas relativas a Curriculum, con «/», como se guardan en la BD.</summary>
/// <param name="RutaPdf">Null si no había PDF (Word ha fallado).</param>
/// <param name="HashPdf">SHA-256 del PDF dejado, para el documento; null sin PDF.</param>
public sealed record GuiaEscrita(string RutaMd, string? RutaPdf, string? HashPdf);

/// <summary>
/// Deja la guía de una PrepararEntrevista (F15) en <c>Curriculum\Candidaturas\&lt;semana&gt;\</c>:
/// <c>Entrevista_&lt;Persona&gt;_&lt;Empresa&gt;.md</c> y, si lo hay, su <c>.pdf</c>. Hermano de
/// <see cref="EscritorCandidaturas"/> con sus mismas reglas: solo archivos nuevos (si cualquiera de los dos nombres está
/// cogido, los dos llevan «_2», «_3»…), nunca pisa, mueve ni borra nada, solo en una carpeta de semana bajo Candidaturas (la
/// crea si falta), pasando por <see cref="RutaSegura"/> (sin «..» ni enlaces por el camino) y apuntando lo que escribe en
/// <see cref="EscriturasDeLaApp"/>. Es lo único de la app que deja un <c>.md</c> en Candidaturas: <see cref="RutaSegura"/>
/// solo admite .pdf y .docx, así que la ruta se comprueba como la del PDF del mismo nombre y luego se cambia la extensión.
/// </summary>
/// <param name="nombreArchivos">El valor de <c>Preparacion:NombreArchivos</c> (la persona de los nombres).</param>
public sealed class EscritorGuiaEntrevista(RutasCurriculum rutas, string? nombreArchivos, EscriturasDeLaApp? escrituras = null)
{
    /// <summary>
    /// La carpeta de la semana de la guía: la del CV vigente si está justo en una carpeta de semana de Candidaturas; si no,
    /// la de su última preparación; si no, la semana del envío; si no, la de ahora (siempre contando el día en Madrid).
    /// </summary>
    /// <param name="rutaCv">La ruta relativa del CV vigente; null si no hay.</param>
    /// <param name="carpetaPreparacion">La <c>CarpetaSemana</c> de la última preparación; null si no hay.</param>
    public static string Semana(string? rutaCv, string? carpetaPreparacion, DateTime? fechaEnvioUtc, DateTime ahoraUtc)
    {
        if (rutaCv?.Replace('\\', '/').Split('/') is [var candidaturas, var semana, _]
            && RutaSegura.Comparador.Equals(candidaturas, RutasCurriculum.CarpetaCandidaturas) && EscritorCandidaturas.EsSemana(semana))
            return semana;
        if (EscritorCandidaturas.EsSemana(carpetaPreparacion)) return carpetaPreparacion!;
        return CarpetasSemana.Nombre(fechaEnvioUtc ?? ahoraUtc);
    }

    /// <summary>
    /// Escribe <paramref name="markdown"/> (UTF-8 sin BOM) y copia <paramref name="origenPdf"/> con el mismo nombre nuevo.
    /// </summary>
    /// <param name="semana">El nombre de la carpeta de la semana (<see cref="Semana"/>).</param>
    /// <param name="origenPdf">Ruta completa del PDF ya hecho (fuera de Curriculum); null si no lo hay.</param>
    /// <param name="reutilizarIguales">Para «Guardar otra vez»: un archivo de la guía (con cualquier sufijo) que ya está con
    /// el mismo contenido que el que se iba a dejar no cuenta como cogido y no se vuelve a escribir; así se añade el PDF que
    /// faltaba al lado de su <c>.md</c>. Los que tienen otro contenido nunca se tocan.</param>
    /// <exception cref="ValidacionException"><paramref name="semana"/> no es una carpeta de semana, o la ruta no es segura.</exception>
    /// <exception cref="ReglaNegocioException">No está la carpeta Curriculum, falta la persona configurada o mientras se
    /// escribía apareció otro archivo con el mismo nombre.</exception>
    /// <exception cref="IOException">No se puede leer el PDF o escribir en la carpeta.</exception>
    public GuiaEscrita Escribir(string? empresa, string semana, string markdown, string? origenPdf, bool reutilizarIguales = false)
    {
        if (!EscritorCandidaturas.EsSemana(semana)) throw new ValidacionException(EscritorCandidaturas.MensajeSemanaNoValida);
        if (!rutas.HayCarpeta) throw new ReglaNegocioException(RutasCurriculum.MensajeSinCarpeta);
        var raiz = rutas.Carpeta!;
        var relativa = $"{RutasCurriculum.CarpetaCandidaturas}/{semana}";
        var carpeta = Path.Combine(raiz, RutasCurriculum.CarpetaCandidaturas, semana);

        var contenidoMd = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(markdown);
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [".md"] = EscriturasDeLaApp.Hash(contenidoMd) };
        if (origenPdf is not null) hashes[".pdf"] = EscriturasDeLaApp.HashDe(origenPdf);

        // También los enlaces y carpetas: con un enlace roto de ese nombre, la escritura fallaría.
        var existentes = Directory.Exists(carpeta)
            ? Directory.EnumerateFileSystemEntries(carpeta).Select(Path.GetFileName).OfType<string>().ToList()
            : [];
        var iguales = reutilizarIguales ? Iguales(raiz, relativa, existentes, hashes) : new HashSet<string>(RutaSegura.Comparador);
        var nombre = NombresCandidatura.Guia(nombreArchivos, empresa, existentes.Where(n => !iguales.Contains(n)));
        var rutaMd = $"{relativa}/{nombre}.md";
        var rutaPdf = $"{relativa}/{nombre}.pdf";

        // Antes de crear la carpeta: así un «Candidaturas» que sea un enlace se rechaza sin escribir nada al otro lado.
        Resolver(raiz, rutaPdf);
        rutas.CrearSubcarpeta(carpeta);

        // Otra vez justo antes de escribir: entre medias pueden haber cambiado la carpeta por un enlace.
        var md = Path.ChangeExtension(Resolver(raiz, rutaPdf), ".md");
        if (!iguales.Contains(Path.GetFileName(md)))
            Dejar(rutaMd, hashes[".md"], md, destino =>
            {
                using var archivo = new FileStream(destino, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                archivo.Write(contenidoMd);
            });
        if (origenPdf is null) return new GuiaEscrita(rutaMd, null, null);

        var pdf = Resolver(raiz, rutaPdf);
        if (!iguales.Contains(Path.GetFileName(pdf)))
            Dejar(rutaPdf, hashes[".pdf"], pdf, destino => File.Copy(origenPdf, destino, overwrite: false));
        return new GuiaEscrita(rutaMd, rutaPdf, hashes[".pdf"]);
    }

    /// <summary>La ruta del PDF por <see cref="RutaSegura"/>, y que el <c>.md</c> de al lado no sea un enlace.</summary>
    private static string Resolver(string raiz, string rutaPdf)
    {
        var ruta = RutaSegura.Resolver(raiz, rutaPdf);
        if (new FileInfo(Path.ChangeExtension(ruta, ".md")).LinkTarget is not null)
            throw new ValidacionException(RutaSegura.MensajeNoValida, RutaSegura.Campo);
        return ruta;
    }

    /// <summary>Escribe un archivo nuevo apuntándolo antes y después (ver <see cref="EscriturasDeLaApp"/>).</summary>
    private void Dejar(string relativa, string hash, string destino, Action<string> escribir)
    {
        escrituras?.Apuntar(relativa, hash);
        try
        {
            escribir(destino);
            escrituras?.Apuntar(relativa, hash);
        }
        catch (IOException) when (File.Exists(destino) || Directory.Exists(destino))
        {
            // Como en EscritorCandidaturas: si la escritura falla a medias y deja el archivo (disco lleno, antivirus…), el
            // mensaje también es este. No se borra lo que haya quedado: la app nunca borra nada en Curriculum.
            throw new ReglaNegocioException(
                "Mientras se guardaba la guía apareció otro archivo con el mismo nombre en la carpeta de la semana. Vuelve a intentarlo.");
        }
    }

    /// <summary>
    /// De <paramref name="existentes"/>, los archivos «Entrevista_…» con la extensión de uno de <paramref name="hashes"/> y
    /// justo ese contenido. Cada uno se abre por <see cref="Resolver"/>, como lo que se escribe: lo que no pasa (un enlace
    /// por el camino o en el propio archivo) o no se puede leer no es igual (se queda como cogido: nunca se pisa).
    /// </summary>
    private static HashSet<string> Iguales(string raiz, string relativa, List<string> existentes, Dictionary<string, string> hashes)
    {
        var iguales = new HashSet<string>(RutaSegura.Comparador);
        foreach (var nombre in existentes)
        {
            if (!nombre.StartsWith("Entrevista_", StringComparison.OrdinalIgnoreCase)
                || !hashes.TryGetValue(Path.GetExtension(nombre), out var hash))
                continue;
            try
            {
                var ruta = Path.ChangeExtension(Resolver(raiz, $"{relativa}/{Path.ChangeExtension(nombre, ".pdf")}"), Path.GetExtension(nombre));
                var info = new FileInfo(ruta);
                if (info.Exists && info.LinkTarget is null && EscriturasDeLaApp.HashDe(ruta) == hash) iguales.Add(nombre);
            }
            catch (Exception e) when (e is ValidacionException or IOException or UnauthorizedAccessException)
            {
                // Se queda como cogido.
            }
        }
        return iguales;
    }
}
