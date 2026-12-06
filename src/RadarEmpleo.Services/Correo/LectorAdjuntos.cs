using System.Globalization;
using System.Security.Cryptography;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Documentos;

namespace RadarEmpleo.Services.Correo;

/// <summary>Un PDF listo para adjuntar: lo que entra en el resumen y los mismos bytes de los que sale su hash.</summary>
public sealed record AdjuntoLeido(AdjuntoEnvio Adjunto, TipoDocumento Tipo, byte[] Contenido);

/// <summary>Los adjuntos de un borrador nuevo y, si la carta no ha podido ir, el aviso que lo explica.</summary>
public sealed record AdjuntosBorrador(IReadOnlyList<AdjuntoLeido> Adjuntos, string? AvisoCarta);

/// <summary>
/// Lee los PDF que se adjuntan a un correo (F9, apartado 2.4 del plan). Los elige el servidor: los documentos CV y Carta
/// vigentes que publicó la preparación del envío (<see cref="OrigenDocumento.Preparacion"/>), el último de cada tipo. Cada
/// uno tiene que estar, con <see cref="RutaSegura"/>, dentro de Curriculum y en <c>Candidaturas/&lt;CarpetaSemana&gt;/</c>
/// de su preparación; ser un <c>.pdf</c> que empieza por <c>%PDF-</c>; y tener el mismo SHA-256 que dejó la revisión,
/// calculado sobre los mismos bytes que se mandan. Entre todos, como mucho <see cref="OpcionesCorreo.MaximoAdjuntosBytes"/>.
/// Nunca escribe nada. Los mensajes no llevan rutas, solo el nombre del archivo.
/// </summary>
public sealed class LectorAdjuntos(RutasCurriculum rutas, OpcionesCorreo opciones)
{
    public const string CampoAdjuntos = "adjuntosIds";

    public const string MensajeSinAdjuntos = Envio.MensajeSinAdjuntos;
    public const string MensajeAdjuntosNoValidos = "Solo se pueden adjuntar el CV y la carta de la preparación.";
    public const string MensajeSinCv = "El CV tiene que ir adjunto: lo único que se puede quitar es la carta.";

    private static readonly byte[] CabeceraPdf = "%PDF-"u8.ToArray();
    private static readonly CultureInfo Espanol = CultureInfo.GetCultureInfo("es-ES");

    /// <summary>Los documentos de <paramref name="preparacion"/> que se pueden adjuntar: su último CV y su última carta vigentes.</summary>
    /// <param name="documentos">Los de la candidatura (los de otras se ignoran).</param>
    public static IReadOnlyList<Documento> Disponibles(Preparacion preparacion, IEnumerable<Documento> documentos) =>
        Disponibles(preparacion.CandidaturaId, preparacion.Id, documentos);

    /// <summary>
    /// Los de la preparación <paramref name="preparacionId"/> que son de la candidatura <paramref name="candidaturaId"/>: si
    /// la preparación es de otra, ninguno.
    /// </summary>
    public static IReadOnlyList<Documento> Disponibles(int candidaturaId, int preparacionId, IEnumerable<Documento> documentos) =>
        documentos
            .Where(d => d.CandidaturaId == candidaturaId && d.PreparacionId == preparacionId && d.Vigente
                        && d.Origen == OrigenDocumento.Preparacion && d.Tipo is TipoDocumento.CV or TipoDocumento.Carta)
            .GroupBy(d => d.Tipo).Select(g => g.MaxBy(d => d.Id)!)
            .OrderBy(d => d.Tipo).ToList();

    /// <summary>
    /// Lo que ocupa en el disco, para enseñarlo, sin leerlo ni comprobar su contenido (eso lo hace <see cref="Leer"/>). Null
    /// si no hay carpeta o no pasa las mismas reglas de ruta que <see cref="Leer"/>: en la carpeta de la semana
    /// <paramref name="carpetaSemana"/>, un <c>.pdf</c> y <see cref="RutaSegura.Existe"/> (también sin enlaces duros).
    /// </summary>
    public long? Tamano(Documento documento, string carpetaSemana)
    {
        if (!rutas.HayCarpeta || !RutaSegura.Existe(rutas.Carpeta, documento.RutaRelativa)) return null;
        try
        {
            var ruta = RutaSegura.Resolver(rutas.Carpeta!, documento.RutaRelativa);
            if (!EnLaCarpeta(RutaSegura.Relativa(rutas.Carpeta!, ruta), Carpeta(carpetaSemana))) return null;
            return new FileInfo(ruta).Length;
        }
        catch (Exception error) when (error is ValidacionException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Los adjuntos de un borrador nuevo: el CV y, si la hay, la carta. Si solo falla la carta (no está, ha cambiado, no es
    /// un PDF o con ella se pasa del máximo), el borrador va solo con el CV y <see cref="AdjuntosBorrador.AvisoCarta"/> lo
    /// explica; se puede volver a poner al editar.
    /// </summary>
    /// <exception cref="ReglaNegocioException">Lo que falle con el CV, como en <see cref="Leer"/>.</exception>
    public AdjuntosBorrador LeerParaBorrador(Preparacion preparacion, IEnumerable<Documento> documentos)
    {
        var disponibles = Elegir(preparacion, documentos, null);
        var carpeta = Carpeta(preparacion.CarpetaSemana);
        var cv = LeerUno(disponibles.First(d => d.Tipo == TipoDocumento.CV), carpeta);
        if (disponibles.FirstOrDefault(d => d.Tipo == TipoDocumento.Carta) is not { } documentoCarta) return new([cv], null);
        try
        {
            var carta = LeerUno(documentoCarta, carpeta);
            var total = (long)cv.Contenido.Length + carta.Contenido.Length;
            if (total <= opciones.MaximoAdjuntosBytes) return new([cv, carta], null);
            return new([cv], $"La carta no va adjunta: con ella los adjuntos ocuparían {Megas(total)} y el máximo son " +
                             $"{Megas(opciones.MaximoAdjuntosBytes)}.");
        }
        catch (ReglaNegocioException error)
        {
            return new([cv], $"La carta no va adjunta: {error.Message}");
        }
    }

    /// <summary>
    /// Lee los adjuntos de <paramref name="preparacion"/>: todos los <see cref="Disponibles"/> o, con
    /// <paramref name="elegidos"/>, solo esos (el CV siempre).
    /// </summary>
    /// <exception cref="ValidacionException">Algún elegido no es de los disponibles o falta el CV (campo <c>adjuntosIds</c>).</exception>
    /// <exception cref="ReglaNegocioException"><see cref="CodigosEnvio.SinAdjuntos"/> (no hay CV vigente, o un PDF no está,
    /// no se puede leer, no está en la carpeta de la semana o no es un PDF), <see cref="CodigosEnvio.AdjuntoCambiado"/> o
    /// <see cref="CodigosEnvio.AdjuntosDemasiadoGrandes"/>.</exception>
    public IReadOnlyList<AdjuntoLeido> Leer(Preparacion preparacion, IEnumerable<Documento> documentos, IReadOnlyCollection<int>? elegidos = null)
    {
        var carpeta = Carpeta(preparacion.CarpetaSemana);
        var leidos = Elegir(preparacion, documentos, elegidos).Select(d => LeerUno(d, carpeta)).ToList();
        var total = leidos.Sum(l => (long)l.Contenido.Length);
        if (total > opciones.MaximoAdjuntosBytes)
            throw new ReglaNegocioException($"Los adjuntos ocupan {Megas(total)} y el máximo son {Megas(opciones.MaximoAdjuntosBytes)}: " +
                                            "quita la carta o reduce el PDF.", CodigosEnvio.AdjuntosDemasiadoGrandes);
        return leidos;
    }

    /// <summary>Los documentos que se van a leer (con el CV siempre), comprobando lo que no hace falta abrir para saberlo.</summary>
    private List<Documento> Elegir(Preparacion preparacion, IEnumerable<Documento> documentos, IReadOnlyCollection<int>? elegidos)
    {
        var disponibles = Disponibles(preparacion, documentos);
        if (!disponibles.Any(d => d.Tipo == TipoDocumento.CV))
            throw new ReglaNegocioException(MensajeSinAdjuntos, CodigosEnvio.SinAdjuntos);
        if (elegidos is not null)
        {
            if (elegidos.Any(id => disponibles.All(d => d.Id != id)))
                throw new ValidacionException(MensajeAdjuntosNoValidos, CampoAdjuntos);
            disponibles = disponibles.Where(d => elegidos.Contains(d.Id)).ToList();
            if (!disponibles.Any(d => d.Tipo == TipoDocumento.CV))
                throw new ValidacionException(MensajeSinCv, CampoAdjuntos);
        }
        if (!rutas.HayCarpeta) throw new ReglaNegocioException(RutasCurriculum.MensajeSinCarpeta, CodigosEnvio.SinAdjuntos);
        return disponibles.ToList();
    }

    private static string Carpeta(string carpetaSemana) => $"{RutasCurriculum.CarpetaCandidaturas}/{carpetaSemana}";

    private AdjuntoLeido LeerUno(Documento documento, string carpetaSemana)
    {
        var nombre = documento.NombreArchivo;
        if (!ResumenEnvio.EsNombrePdf(nombre)) throw NoAdjuntable(nombre);
        if (!ResumenEnvio.EsHash(documento.HashSha256))
            throw new ReglaNegocioException($"«{nombre}» no tiene la huella de la revisión, así que no se puede saber si es el PDF " +
                                            "revisado: prepara la candidatura otra vez.", CodigosEnvio.SinAdjuntos);
        var raiz = rutas.Carpeta!;
        string ruta;
        try
        {
            ruta = RutaSegura.Resolver(raiz, documento.RutaRelativa);
        }
        catch (ValidacionException)
        {
            throw NoAdjuntable(nombre);
        }
        if (!EnLaCarpeta(RutaSegura.Relativa(raiz, ruta), carpetaSemana)) throw NoAdjuntable(nombre);

        byte[] contenido;
        try
        {
            using var archivo = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.Read);
            // Con el archivo ya abierto: entre Resolver y abrirlo se puede haber cambiado por un enlace.
            if (!EnLaCarpeta(RutaSegura.ComprobarAbierto(raiz, archivo), carpetaSemana)) throw NoAdjuntable(nombre);
            if (archivo.Length > opciones.MaximoAdjuntosBytes)
                throw new ReglaNegocioException($"«{nombre}» ocupa {Megas(archivo.Length)} y el máximo son " +
                                                $"{Megas(opciones.MaximoAdjuntosBytes)}.", CodigosEnvio.AdjuntosDemasiadoGrandes);
            contenido = new byte[archivo.Length];
            archivo.ReadExactly(contenido);
        }
        catch (ValidacionException)
        {
            throw NoAdjuntable(nombre);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ReglaNegocioException(
                $"No se ha podido leer «{nombre}»: puede que esté abierto en otro programa o que se haya movido o borrado. " +
                "Ciérralo o déjalo en su sitio y vuelve a intentarlo.", CodigosEnvio.SinAdjuntos);
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(contenido));
        if (!string.Equals(hash, documento.HashSha256, StringComparison.OrdinalIgnoreCase))
            throw new ReglaNegocioException(
                $"«{nombre}» ha cambiado desde que se revisó: no se envía un PDF distinto del revisado. Vuelve a dejarlo como " +
                "estaba o prepara la candidatura otra vez.", CodigosEnvio.AdjuntoCambiado);
        if (!contenido.AsSpan().StartsWith(CabeceraPdf)) throw NoAdjuntable(nombre);
        return new AdjuntoLeido(new AdjuntoEnvio(documento.Id, nombre, contenido.Length, hash), documento.Tipo, contenido);
    }

    /// <summary>
    /// Si el PDF de <paramref name="documento"/> sigue en su sitio y es el revisado (el de su huella). False si ha cambiado,
    /// no está o no se puede leer: la hoja de una solicitud lo avisa antes de que Eduardo lo suba al portal.
    /// </summary>
    public bool SigueComoSeReviso(Documento documento, string carpetaSemana)
    {
        if (!rutas.HayCarpeta) return false;
        try
        {
            LeerUno(documento, Carpeta(carpetaSemana));
            return true;
        }
        catch (ReglaNegocioException)
        {
            return false;
        }
    }

    /// <summary>
    /// El texto de la carta o del CV (<paramref name="pdf"/>) sin formato, sacado del .docx que la preparación deja al lado
    /// del PDF con el mismo nombre (<see cref="LecturaDocx.TextoPlano"/>), con las mismas reglas de ruta que los PDF. Se abre
    /// solo para leer y sin bloquear a Word. Null si no está, no se puede leer, no es apto o lleva caracteres que no se ven
    /// (<see cref="Textos.PrimerInvisibleSalvoEmoji"/>: «tag», ancho cero, controles de dirección, guion blando…): con
    /// ellos se esconden instrucciones para la IA del portal o para Claude (el CV va al prompt de ResponderFormulario), y
    /// Eduardo copiaría el texto sin verlas. Con null, la hoja lleva el aviso de que no se ha podido sacar el texto, y el
    /// prompt dice que no hay CV.
    /// </summary>
    public string? TextoDocx(Documento pdf, string carpetaSemana)
    {
        if (!rutas.HayCarpeta || !pdf.RutaRelativa.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return null;
        var raiz = rutas.Carpeta!;
        var carpeta = Carpeta(carpetaSemana);
        try
        {
            var ruta = RutaSegura.Resolver(raiz, pdf.RutaRelativa[..^4] + ".docx");
            if (!EnLaCarpeta(RutaSegura.Relativa(raiz, ruta), carpeta, ".docx")) return null;
            using var archivo = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (!EnLaCarpeta(RutaSegura.ComprobarAbierto(raiz, archivo), carpeta, ".docx")) return null;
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

    /// <summary>¿Está <paramref name="relativa"/> justo dentro de <paramref name="carpeta"/>, sin subcarpetas?</summary>
    private static bool EnLaCarpeta(string relativa, string carpeta, string extension = ".pdf")
    {
        var barra = relativa.LastIndexOf('/');
        return barra > 0 && RutaSegura.Comparador.Equals(relativa[..barra], carpeta)
               && relativa[(barra + 1)..].EndsWith(extension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>El 409 de un documento que no se puede adjuntar; su nombre solo sale si es el de un PDF sin nada raro.</summary>
    private static ReglaNegocioException NoAdjuntable(string nombre) =>
        new($"{(ResumenEnvio.EsNombrePdf(nombre) ? $"«{nombre}»" : "Uno de los documentos")} no es un PDF de la carpeta de la " +
            "semana de la preparación: no se puede adjuntar.", CodigosEnvio.SinAdjuntos);

    private static string Megas(long bytes) => (bytes / 1048576.0).ToString("0.#", Espanol) + " MB";
}
