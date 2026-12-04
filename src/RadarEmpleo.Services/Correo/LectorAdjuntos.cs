using System.Globalization;
using System.Security.Cryptography;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Services.Correo;

/// <summary>Un PDF listo para adjuntar: lo que entra en el resumen y los mismos bytes de los que sale su hash.</summary>
public sealed record AdjuntoLeido(AdjuntoEnvio Adjunto, TipoDocumento Tipo, byte[] Contenido);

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
        documentos
            .Where(d => d.CandidaturaId == preparacion.CandidaturaId && d.PreparacionId == preparacion.Id && d.Vigente
                        && d.Origen == OrigenDocumento.Preparacion && d.Tipo is TipoDocumento.CV or TipoDocumento.Carta)
            .GroupBy(d => d.Tipo).Select(g => g.MaxBy(d => d.Id)!)
            .OrderBy(d => d.Tipo).ToList();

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

        var carpeta = $"{RutasCurriculum.CarpetaCandidaturas}/{preparacion.CarpetaSemana}";
        var leidos = disponibles.Select(d => LeerUno(d, carpeta)).ToList();
        var total = leidos.Sum(l => (long)l.Contenido.Length);
        if (total > opciones.MaximoAdjuntosBytes) throw DemasiadoGrandes(total);
        return leidos;
    }

    private AdjuntoLeido LeerUno(Documento documento, string carpetaSemana)
    {
        var nombre = documento.NombreArchivo;
        if (!ResumenEnvio.EsNombrePdf(nombre)) throw NoAdjuntable(nombre);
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
            if (archivo.Length > opciones.MaximoAdjuntosBytes) throw DemasiadoGrandes(archivo.Length);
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
                $"No he podido leer «{nombre}»: puede que esté abierto en otro programa o que se haya movido o borrado. " +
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

    /// <summary>¿Está <paramref name="relativa"/> justo dentro de <paramref name="carpeta"/>, sin subcarpetas?</summary>
    private static bool EnLaCarpeta(string relativa, string carpeta)
    {
        var barra = relativa.LastIndexOf('/');
        return barra > 0 && RutaSegura.Comparador.Equals(relativa[..barra], carpeta)
               && relativa[(barra + 1)..].EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>El 409 de un documento que no se puede adjuntar; su nombre solo sale si es el de un PDF sin nada raro.</summary>
    private static ReglaNegocioException NoAdjuntable(string nombre) =>
        new($"{(ResumenEnvio.EsNombrePdf(nombre) ? $"«{nombre}»" : "Uno de los documentos")} no es un PDF de la carpeta de la " +
            "semana de la preparación: no se puede adjuntar.", CodigosEnvio.SinAdjuntos);

    private ReglaNegocioException DemasiadoGrandes(long bytes) =>
        new($"Los adjuntos ocupan {Megas(bytes)} y el máximo son {Megas(opciones.MaximoAdjuntosBytes)}: quita la carta o " +
            "reduce el PDF.", CodigosEnvio.AdjuntosDemasiadoGrandes);

    private static string Megas(long bytes) => (bytes / 1048576.0).ToString("0.#", Espanol) + " MB";
}
