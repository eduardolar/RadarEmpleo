using System.Security.Cryptography;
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
/// <para>
/// La única excepción a «nunca sobrescribe» es <see cref="DocumentoCorregidoService"/> («Ya lo he corregido»): a petición
/// de la persona, sustituye el PDF vigente que publicó la propia app por el que saca del .docx corregido, de forma atómica
/// (temporal al lado y mover encima), y el .docx no lo toca.
/// </para>
/// </summary>
/// <param name="nombreArchivos">El valor de <c>Preparacion:NombreArchivos</c> (la persona de los nombres).</param>
/// <param name="escrituras">Donde se apunta lo que se copia (<see cref="EscriturasDeLaApp"/>), para que la foto de un Rastreo
/// en marcha no lo tome por ajeno.</param>
public sealed class EscritorCandidaturas(RutasCurriculum rutas, IClock reloj, string? nombreArchivos, EscriturasDeLaApp? escrituras = null)
{
    public const string MensajeSemanaNoValida = "La carpeta de la semana no es válida.";

    /// <summary>
    /// Copia <paramref name="archivos"/> (un CV y, si la hay, una carta, cada uno en .docx, .pdf o los dos) con
    /// nombres nuevos del mismo juego. Si alguno ya existe, todo el juego lleva el mismo sufijo («_2»…).
    /// </summary>
    /// <returns>Lo copiado (o reutilizado), en el mismo orden que <paramref name="archivos"/>.</returns>
    /// <param name="semana">La carpeta de la semana (<see cref="CarpetasSemana.Nombre(DateTime)"/>) en la que se dejan; por
    /// defecto, la de ahora. La de una preparación es la de cuando se pidió, para que los nombres sean los que se anunciaron.</param>
    /// <param name="reutilizarIguales">Para poder repetir una publicación sin duplicar nada: un archivo de este juego (con
    /// cualquier sufijo) que ya está en la carpeta con el mismo contenido que el que se iba a copiar no cuenta como ocupado
    /// y no se vuelve a copiar. Los que tienen otro contenido nunca se tocan.</param>
    /// <exception cref="ValidacionException">El stack no es válido, un archivo no es .docx ni .pdf o <paramref name="semana"/>
    /// no es el nombre de una carpeta de semana.</exception>
    /// <exception cref="ReglaNegocioException">No está la carpeta Curriculum, falta la persona configurada o
    /// mientras se copiaba apareció otro archivo con el mismo nombre.</exception>
    /// <exception cref="ArgumentException">Falta el CV, sobra un tipo o hay dos archivos del mismo tipo y extensión.</exception>
    public IReadOnlyList<ArchivoEscrito> Escribir(string? stack, string? empresa, IReadOnlyList<ArchivoCandidatura> archivos,
        string? semana = null, bool reutilizarIguales = false)
    {
        ComprobarArchivos(archivos);
        ComprobarSemana(semana);
        if (!rutas.HayCarpeta) throw new ReglaNegocioException(RutasCurriculum.MensajeSinCarpeta);
        var raiz = rutas.Carpeta!;

        semana ??= CarpetasSemana.Nombre(reloj.AhoraUtc);
        var relativa = $"{RutasCurriculum.CarpetaCandidaturas}/{semana}";
        var carpeta = Path.Combine(raiz, RutasCurriculum.CarpetaCandidaturas, semana);
        var conCarta = archivos.Any(a => a.Tipo == TipoDocumento.Carta);
        // También los enlaces y carpetas: con un enlace roto de ese nombre, la copia fallaría.
        IEnumerable<string> existentes = Directory.Exists(carpeta)
            ? Directory.EnumerateFileSystemEntries(carpeta).Select(Path.GetFileName).OfType<string>().ToList()
            : [];
        // Los nombres de los iguales a lo que se va a copiar, que se reutilizan (como compara nombres el sistema de archivos).
        var iguales = reutilizarIguales
            ? Iguales(raiz, relativa, NombresCandidatura.Elegir(nombreArchivos, stack, empresa, conCarta, []), archivos, existentes)
            : new HashSet<string>(RutaSegura.Comparador);
        var juego = NombresCandidatura.Elegir(nombreArchivos, stack, empresa, conCarta, existentes.Where(n => !iguales.Contains(n)));

        var destinos = archivos
            .Select(a => new ArchivoEscrito(a.Tipo,
                $"{relativa}/{juego.Base(a.Tipo)}{Path.GetExtension(a.Origen).ToLowerInvariant()}"))
            .ToList();

        // Antes de crear la carpeta: así un «Candidaturas» que sea un enlace se rechaza sin escribir nada al otro lado.
        foreach (var destino in destinos) RutaSegura.Resolver(raiz, destino.RutaRelativa);
        rutas.CrearSubcarpeta(carpeta);

        for (var i = 0; i < archivos.Count; i++)
        {
            // Otra vez justo antes de copiar: entre medias pueden haber cambiado la carpeta por un enlace.
            var ruta = RutaSegura.Resolver(raiz, destinos[i].RutaRelativa);
            if (iguales.Contains(Path.GetFileName(ruta))) continue;
            // Antes y después de copiar (ver EscriturasDeLaApp).
            var hash = escrituras is null ? null : EscriturasDeLaApp.HashDe(archivos[i].Origen);
            if (hash is not null) escrituras!.Apuntar(destinos[i].RutaRelativa, hash);
            try
            {
                File.Copy(archivos[i].Origen, ruta, overwrite: false);
                if (hash is not null) escrituras!.Apuntar(destinos[i].RutaRelativa, hash);
            }
            catch (IOException) when (File.Exists(ruta) || Directory.Exists(ruta))
            {
                throw new ReglaNegocioException(
                    "Mientras se guardaba la candidatura apareció otro archivo con el mismo nombre en la carpeta de la semana. Vuelve a intentarlo.");
            }
        }
        return destinos;
    }

    /// <summary>
    /// De <paramref name="existentes"/>, los que son un archivo de <paramref name="primero"/> (el juego sin sufijo) con
    /// cualquier sufijo y tienen el mismo contenido que el archivo de <paramref name="archivos"/> de su tipo y extensión.
    /// Lo que no se puede leer (o no pasa por <see cref="RutaSegura"/>) no es igual.
    /// </summary>
    private static HashSet<string> Iguales(string raiz, string relativa, JuegoNombres primero, IReadOnlyList<ArchivoCandidatura> archivos,
        IEnumerable<string> existentes)
    {
        var iguales = new HashSet<string>(RutaSegura.Comparador);
        foreach (var nombre in existentes)
        {
            var archivo = archivos.FirstOrDefault(a =>
                Path.GetExtension(nombre).Equals(Path.GetExtension(a.Origen), StringComparison.OrdinalIgnoreCase)
                && EsDelJuego(Path.GetFileNameWithoutExtension(nombre), primero.Base(a.Tipo)));
            if (archivo is null) continue;
            try
            {
                if (MismoContenido(RutaSegura.Resolver(raiz, $"{relativa}/{nombre}"), archivo.Origen)) iguales.Add(nombre);
            }
            catch (Exception e) when (e is ValidacionException or IOException or UnauthorizedAccessException)
            {
                // Se queda como ocupado: nunca se pisa.
            }
        }
        return iguales;
    }

    /// <summary>«CV_…_Acme», «CV_…_Acme_2»… para la base «CV_…_Acme» (mayúsculas y minúsculas cuentan igual).</summary>
    private static bool EsDelJuego(string nombre, string baseJuego)
    {
        if (!nombre.StartsWith(baseJuego, StringComparison.OrdinalIgnoreCase)) return false;
        var resto = nombre[baseJuego.Length..];
        return resto.Length == 0 || (resto.Length > 1 && resto[0] == '_' && resto[1..].All(char.IsAsciiDigit));
    }

    private static bool MismoContenido(string ruta, string otra)
    {
        if (!File.Exists(ruta) || new FileInfo(ruta).Length != new FileInfo(otra).Length) return false;
        using var uno = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var dos = new FileStream(otra, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return SHA256.HashData(uno).AsSpan().SequenceEqual(SHA256.HashData(dos));
    }

    /// <summary>
    /// La semana que llega tiene que ser el nombre de una carpeta de semana (<see cref="CarpetasSemana.Lunes"/>), sin
    /// separadores ni «..»: es una sola carpeta dentro de Candidaturas. Null es la de ahora.
    /// </summary>
    private static void ComprobarSemana(string? semana)
    {
        if (semana is not null && !EsSemana(semana)) throw new ValidacionException(MensajeSemanaNoValida);
    }

    /// <summary>¿Es el nombre de una carpeta de semana (<see cref="CarpetasSemana.Lunes"/>), sin separadores ni «..»?</summary>
    internal static bool EsSemana(string? semana) =>
        CarpetasSemana.Lunes(semana) is not null && semana!.IndexOfAny(['/', '\\']) < 0 && !semana.Contains("..");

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
