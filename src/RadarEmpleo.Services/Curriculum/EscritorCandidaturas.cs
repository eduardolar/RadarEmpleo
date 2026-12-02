using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Curriculum;

/// <summary>Un documento preparado por la app que hay que dejar en Curriculum: su tipo (CV o carta) y dónde está ahora.</summary>
/// <param name="Origen">Ruta completa del .docx o .pdf ya generado (fuera de Curriculum).</param>
public sealed record ArchivoCandidatura(TipoDocumento Tipo, string Origen);

/// <summary>Un documento ya copiado: su tipo y su ruta relativa a Curriculum, con «/», como se guarda en la BD.</summary>
public sealed record ArchivoEscrito(TipoDocumento Tipo, string RutaRelativa);

/// <summary>
/// Copia en <c>Curriculum\Candidaturas\&lt;semana de ahora&gt;\</c> los CV y cartas que prepara la app, con los
/// nombres de <see cref="NombresCandidatura"/>. Además del radar, es lo único que la app escribe en Curriculum,
/// y con estas reglas: solo archivos nuevos (nunca sobrescribe), solo .docx y .pdf, solo en la carpeta de la
/// semana (la crea si falta), pasando por <see cref="RutaSegura"/> (sin «..» ni enlaces por el camino), y nunca
/// mueve ni borra nada, ni siquiera lo suyo si una copia falla a medias.
/// </summary>
/// <param name="nombreArchivos">El valor de <c>Preparacion:NombreArchivos</c> (la persona de los nombres).</param>
public sealed class EscritorCandidaturas(RutasCurriculum rutas, IClock reloj, string? nombreArchivos)
{
    /// <summary>
    /// Copia <paramref name="archivos"/> (un CV y, si la hay, una carta, cada uno en .docx, .pdf o los dos) con
    /// nombres nuevos del mismo juego. Si alguno ya existe, todo el juego lleva el mismo sufijo («_2»…).
    /// </summary>
    /// <returns>Lo copiado, en el mismo orden que <paramref name="archivos"/>.</returns>
    /// <exception cref="ValidacionException">El stack no es válido o un archivo no es .docx ni .pdf.</exception>
    /// <exception cref="ReglaNegocioException">No está la carpeta Curriculum, falta la persona configurada o
    /// mientras se copiaba apareció otro archivo con el mismo nombre.</exception>
    /// <exception cref="ArgumentException">Falta el CV, sobra un tipo o hay dos archivos del mismo tipo y extensión.</exception>
    public IReadOnlyList<ArchivoEscrito> Escribir(string? stack, string? empresa, IReadOnlyList<ArchivoCandidatura> archivos)
    {
        ComprobarArchivos(archivos);
        if (!rutas.HayCarpeta) throw new ReglaNegocioException(RutasCurriculum.MensajeSinCarpeta);
        var raiz = rutas.Carpeta!;

        var semana = CarpetasSemana.Nombre(reloj.AhoraUtc);
        var carpeta = Path.Combine(raiz, RutasCurriculum.CarpetaCandidaturas, semana);
        // También los enlaces y carpetas: con un enlace roto de ese nombre, la copia fallaría.
        var existentes = Directory.Exists(carpeta)
            ? Directory.EnumerateFileSystemEntries(carpeta).Select(Path.GetFileName).OfType<string>()
            : [];
        var juego = NombresCandidatura.Elegir(nombreArchivos, stack, empresa,
            archivos.Any(a => a.Tipo == TipoDocumento.Carta), existentes);

        var destinos = archivos
            .Select(a => new ArchivoEscrito(a.Tipo,
                $"{RutasCurriculum.CarpetaCandidaturas}/{semana}/{juego.Base(a.Tipo)}{Path.GetExtension(a.Origen).ToLowerInvariant()}"))
            .ToList();

        // Antes de crear la carpeta: así un «Candidaturas» que sea un enlace se rechaza sin escribir nada al otro lado.
        foreach (var destino in destinos) RutaSegura.Resolver(raiz, destino.RutaRelativa);
        Directory.CreateDirectory(carpeta);

        for (var i = 0; i < archivos.Count; i++)
        {
            // Otra vez justo antes de copiar: entre medias pueden haber cambiado la carpeta por un enlace.
            var ruta = RutaSegura.Resolver(raiz, destinos[i].RutaRelativa);
            try
            {
                File.Copy(archivos[i].Origen, ruta, overwrite: false);
            }
            catch (IOException) when (File.Exists(ruta) || Directory.Exists(ruta))
            {
                throw new ReglaNegocioException(
                    "Mientras se guardaba la candidatura apareció otro archivo con el mismo nombre en la carpeta de la semana. Vuelve a intentarlo.");
            }
        }
        return destinos;
    }

    /// <summary>Lo que llega tiene que ser un juego: un CV, como mucho una carta, y cada uno en .docx y/o .pdf.</summary>
    private static void ComprobarArchivos(IReadOnlyList<ArchivoCandidatura> archivos)
    {
        if (archivos.Any(a => !ReglasDocumento.EsExtensionPermitida(a.Origen)))
            throw new ValidacionException("Solo se pueden guardar documentos PDF o Word (.docx).");
        if (archivos.Any(a => a.Tipo is not (TipoDocumento.CV or TipoDocumento.Carta)))
            throw new ArgumentException("Una candidatura solo lleva CV y carta.", nameof(archivos));
        if (!archivos.Any(a => a.Tipo == TipoDocumento.CV))
            throw new ArgumentException("Falta el CV.", nameof(archivos));
        if (archivos.GroupBy(a => (a.Tipo, Path.GetExtension(a.Origen).ToLowerInvariant())).Any(g => g.Count() > 1))
            throw new ArgumentException("Hay dos archivos del mismo tipo y extensión.", nameof(archivos));
    }
}
