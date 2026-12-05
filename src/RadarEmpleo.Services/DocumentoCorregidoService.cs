using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Pdf;

namespace RadarEmpleo.Services;

/// <summary>
/// «Ya lo he corregido» (F9): la persona ha corregido a mano en el Word lo que la app no cambia (lo que el revisor pidió en
/// «revisar a mano») y la app vuelve a sacar el PDF de ese .docx y lo acepta como el documento revisado, con su SHA-256
/// nuevo. Pasos:
/// <list type="number">
/// <item>Comprueba que la preparación está Lista, que el documento vigente de ese tipo es el que se tenía abierto
/// (<c>fechaAltaLeida</c>), que la candidatura no está enviada ni con un correo enviándose, enviado o sin confirmar (un
/// borrador sí vale) y que el .docx del mismo nombre está al lado del PDF, dentro de Curriculum y sin enlaces
/// (<see cref="RutaSegura"/>).</item>
/// <item>Copia el .docx a una carpeta temporal y lo pasa a PDF ahí con <see cref="IConversorPdf"/>, en la misma petición
/// (como la redacción: Word va de uno en uno). Tiene que ocupar una página.</item>
/// <item>Con el turno de <see cref="GuardiaEnvios"/> (no se cruza con un «Enviar correo»), lo vuelve a comprobar todo,
/// sustituye el PDF de la carpeta de la semana (temporal al lado y mover: nunca queda a medias; el .docx no se toca) y
/// guarda el hash, la fecha y una nota en la ficha; quita los avisos «revisar a mano» de ese documento y, si hay un
/// borrador de correo, le vuelve a leer los adjuntos para que su <c>hashResumen</c> cambie.</item>
/// </list>
/// Es la única vez que la app sustituye un archivo de Curriculum, y solo el PDF que ella misma publicó, porque lo pide la
/// persona. Aunque el borrador no se pudiera actualizar, ya no se puede enviar el PDF viejo: al confirmar, el resumen con el
/// PDF nuevo no es el guardado (<see cref="CodigosEnvio.ResumenCambiado"/>).
/// </summary>
public sealed class DocumentoCorregidoService(IDbContextFactory<AppDbContext> factory, IClock reloj, RutasCurriculum rutas,
    IConversorPdf conversor, GuardiaEnvios guardia, LectorAdjuntos lector, IExportadorRadar exportador,
    ILogger<DocumentoCorregidoService> log, EscriturasDeLaApp? escrituras = null)
{
    public const string CampoFechaAltaLeida = "fechaAltaLeida";
    public const string MensajeFaltaVersion = "Falta la versión del documento que tenías abierto. Recarga la página y vuelve a intentarlo.";
    public const string MensajeNoLista = "Solo se puede dar por corregido un documento de una preparación lista.";
    public const string MensajeSinDocumento = "Esta preparación no tiene ese documento en la ficha.";
    public const string MensajeCambiado = "El documento ha cambiado desde que lo abriste. Recarga la página y vuelve a intentarlo.";
    public const string MensajeEnvioEnMarcha = "El correo de esta candidatura ya se está enviando, ha salido o está sin confirmar: el PDF ya no se cambia.";
    public const string MensajeRellenando = "La candidatura se está enviando por el portal de la oferta: el PDF ya no se cambia.";
    public const string MensajePortalPendiente =
        "Hay una solicitud por el portal abierta con este PDF: si aún no la has enviado, descártala en la ficha, corrige el PDF y " +
        "vuelve a abrirla; si ya la has enviado, pulsa «Ya la he enviado».";
    public const string MensajePortalEnviada = "La candidatura ya se ha enviado por el portal de la oferta: el PDF ya no se cambia.";
    public const string MensajeGuardadoCruzado =
        "El PDF nuevo ya está en la carpeta, pero la ficha ha cambiado a la vez y no se ha podido guardar: pulsa otra vez «Ya lo he corregido».";
    public const string MensajeNoSeLee = "No se ha podido leer el Word: puede que esté bloqueado. Ciérralo y vuelve a pulsar «Ya lo he corregido».";
    public const string MensajeWordSinCambios =
        "El Word no ha cambiado desde que la app lo preparó: guárdalo con tu corrección y vuelve a pulsar «Ya lo he corregido».";
    public const string MensajeNoSeSustituye = "No se ha podido dejar el PDF nuevo en la carpeta de la semana: puede que el PDF esté abierto. Ciérralo y vuelve a intentarlo.";

    /// <summary>
    /// Vuelve a sacar el PDF del documento <paramref name="tipo"/> (CV o carta) de la preparación desde su .docx corregido.
    /// </summary>
    /// <returns>false si la preparación no existe (404).</returns>
    /// <exception cref="ValidacionException">Falta <paramref name="fechaAltaLeida"/>.</exception>
    /// <exception cref="ReglaNegocioException">409: <see cref="CodigosPreparacion.Cambiada"/> (no está Lista o el documento
    /// ya no es el que se vio), <see cref="CodigosEnvio.YaEnviada"/>, <see cref="CodigosEnvio.Activo"/> (con
    /// <c>envioActivoId</c>) o <see cref="CodigosPreparacion.NoCorregible"/> (no está el Word, no ocupa una página…).</exception>
    public async Task<bool> CorregirAsync(int preparacionId, TipoDocumento tipo, DateTime? fechaAltaLeida, CancellationToken cancelacion = default)
    {
        if (fechaAltaLeida is null) throw new ValidacionException(MensajeFaltaVersion, CampoFechaAltaLeida);
        var leida = Fechas.AUtc(fechaAltaLeida.Value);

        string docx, pdf;
        await using (var db = await factory.CreateDbContextAsync(cancelacion))
        {
            if (await CargarAsync(db, preparacionId, cancelacion) is not { } p) return false;
            (docx, pdf) = Comprobar(p.Preparacion, p.Envios, tipo, leida);
        }

        var temporal = Path.Combine(Path.GetTempPath(), "RadarEmpleo-corregido", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporal);
        try
        {
            var pdfNuevo = await ConvertirAsync(docx, temporal, tipo, cancelacion);
            using (await guardia.EntrarAsync(cancelacion))
            {
                await GuardarAsync(preparacionId, tipo, leida, pdfNuevo, cancelacion);
            }
        }
        finally
        {
            try
            {
                Directory.Delete(temporal, recursive: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                log.LogWarning("No se ha podido borrar la carpeta temporal de un PDF corregido ({Fallo}).", DatosEnLog.Fallo(error));
            }
        }
        await exportador.ExportarAsync();
        return true;
    }

    private sealed record Cargada(Preparacion Preparacion, List<Envio> Envios);

    private static async Task<Cargada?> CargarAsync(AppDbContext db, int preparacionId, CancellationToken cancelacion)
    {
        var preparacion = await db.Preparaciones
            .Include(p => p.Candidatura).ThenInclude(c => c.Documentos)
            .FirstOrDefaultAsync(p => p.Id == preparacionId, cancelacion);
        if (preparacion is null) return null;
        var envios = await db.Envios.Where(e => e.CandidaturaId == preparacion.CandidaturaId).ToListAsync(cancelacion);
        return new Cargada(preparacion, envios);
    }

    /// <summary>Lo que se comprueba antes de convertir y otra vez antes de guardar. Devuelve las rutas del .docx y del PDF.</summary>
    private (string Docx, string Pdf) Comprobar(Preparacion preparacion, IReadOnlyList<Envio> envios, TipoDocumento tipo, DateTime leida)
    {
        if (preparacion.Estado != EstadoPreparacion.Lista)
            throw new ReglaNegocioException(MensajeNoLista, CodigosPreparacion.Cambiada);
        if (envios.Where(e => e.Ocupa && e.Estado != EstadoEnvio.EsperaTuOk).MaxBy(e => e.Id) is { } activo)
            throw new ReglaNegocioException(MensajeEnvioActivo(activo), CodigosEnvio.Activo)
            {
                Extensiones = new Dictionary<string, object?> { ["envioActivoId"] = activo.Id }
            };
        if (preparacion.Candidatura.Estado is EstadoCandidatura.Enviada or EstadoCandidatura.Entrevista or EstadoCandidatura.Oferta)
            throw new ReglaNegocioException(ReglasEnvio.MensajeYaEnviada, CodigosEnvio.YaEnviada);
        var documento = Documento(preparacion, tipo)
            ?? throw new ReglaNegocioException(MensajeSinDocumento, CodigosPreparacion.NoCorregible);
        if (documento.FechaAlta != leida) throw new ReglaNegocioException(MensajeCambiado, CodigosPreparacion.Cambiada);
        if (!rutas.HayCarpeta) throw new ReglaNegocioException(RutasCurriculum.MensajeSinCarpeta, CodigosPreparacion.NoCorregible);

        var carpetaSemana = $"{RutasCurriculum.CarpetaCandidaturas}/{preparacion.CarpetaSemana}/";
        var relativaDocx = Path.ChangeExtension(documento.RutaRelativa, ".docx");
        if (!documento.RutaRelativa.StartsWith(carpetaSemana, StringComparison.Ordinal)
            || documento.RutaRelativa.IndexOf('/', carpetaSemana.Length) >= 0
            || !documento.RutaRelativa.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            throw new ReglaNegocioException("Ese PDF no está en la carpeta de la semana de la preparación.", CodigosPreparacion.NoCorregible);
        if (!RutaSegura.Existe(rutas.Carpeta, relativaDocx))
            throw new ReglaNegocioException($"No está «{Path.GetFileName(relativaDocx)}» al lado del PDF, en la carpeta de la semana: " +
                                            "déjalo ahí con el mismo nombre y vuelve a intentarlo.", CodigosPreparacion.NoCorregible);
        string docx, pdf;
        try
        {
            (docx, pdf) = (RutaSegura.Resolver(rutas.Carpeta!, relativaDocx), RutaSegura.Resolver(rutas.Carpeta!, documento.RutaRelativa));
        }
        catch (ValidacionException)
        {
            throw new ReglaNegocioException("Ese documento no está en un sitio válido de Curriculum.", CodigosPreparacion.NoCorregible);
        }
        // Sin guardar, el Word es el que la app sacó: dar el PDF por corregido quitaría los avisos sin haber corregido nada.
        if (File.GetLastWriteTimeUtc(docx) <= Fechas.AUtc(documento.FechaAlta))
            throw new ReglaNegocioException(MensajeWordSinCambios, CodigosPreparacion.NoCorregible);
        return (docx, pdf);
    }

    /// <summary>Por qué <paramref name="activo"/> impide cambiar el PDF, según su canal y su estado.</summary>
    private static string MensajeEnvioActivo(Envio activo) => activo switch
    {
        { Estado: EstadoEnvio.Rellenando } => MensajeRellenando,
        { Canal: CanalEnvio.Correo } => MensajeEnvioEnMarcha,
        { Estado: EstadoEnvio.LoTerminasTu } => MensajePortalPendiente,
        { Estado: EstadoEnvio.Enviada } => MensajePortalEnviada,
        _ => MensajeRellenando
    };

    /// <summary>El vigente de ese tipo publicado por la preparación (el que se adjunta).</summary>
    private static Documento? Documento(Preparacion preparacion, TipoDocumento tipo) =>
        LectorAdjuntos.Disponibles(preparacion, preparacion.Candidatura.Documentos).FirstOrDefault(d => d.Tipo == tipo);

    /// <summary>Copia el .docx (comprobado ya abierto) a <paramref name="temporal"/> y lo pasa a PDF ahí. Devuelve la ruta del PDF.</summary>
    private async Task<string> ConvertirAsync(string docx, string temporal, TipoDocumento tipo, CancellationToken cancelacion)
    {
        var copia = Path.Combine(temporal, "documento.docx");
        try
        {
            await using var original = new FileStream(docx, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            // Con el archivo ya abierto: entre la comprobación y abrirlo se puede haber cambiado por un enlace.
            RutaSegura.ComprobarAbierto(rutas.Carpeta!, original);
            await using var destino = new FileStream(copia, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await original.CopyToAsync(destino, cancelacion);
        }
        catch (ValidacionException)
        {
            throw new ReglaNegocioException("Ese documento no está en un sitio válido de Curriculum.", CodigosPreparacion.NoCorregible);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ReglaNegocioException(MensajeNoSeLee, CodigosPreparacion.NoCorregible);
        }

        var pdf = Path.Combine(temporal, "documento.pdf");
        var nombre = tipo == TipoDocumento.CV ? "el CV" : "la carta";
        ResultadoConversionPdf paginas;
        try
        {
            paginas = await conversor.ConvertirAsync(copia, pdf, cancelacion);
        }
        catch (ConversionPdfException error)
        {
            log.LogWarning("No se ha podido pasar a PDF {Documento} corregido ({Fallo}): {Detalle}", tipo, error.Fallo, error.Detalle);
            throw new ReglaNegocioException($"No se ha podido pasar {nombre} a PDF: {error.Message}", CodigosPreparacion.NoCorregible);
        }
        if (Math.Max(paginas.PaginasWord, paginas.PaginasPdf) != PublicadorPreparacion.PaginasPublicadas)
            throw new ReglaNegocioException($"Con la corrección, {nombre} ocupa más de una página: déjalo en una y vuelve a pulsar «Ya lo he corregido».",
                CodigosPreparacion.NoCorregible);
        return pdf;
    }

    private async Task GuardarAsync(int preparacionId, TipoDocumento tipo, DateTime leida, string pdfNuevo, CancellationToken cancelacion)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        if (await CargarAsync(db, preparacionId, cancelacion) is not { } p)
            throw new ReglaNegocioException(MensajeNoLista, CodigosPreparacion.Cambiada);
        var (docx, pdf) = Comprobar(p.Preparacion, p.Envios, tipo, leida);
        var preparacion = p.Preparacion;
        var documento = Documento(preparacion, tipo)!;

        var contenido = await File.ReadAllBytesAsync(pdfNuevo, cancelacion);
        Sustituir(pdf, documento.RutaRelativa, contenido);

        var ahora = reloj.AhoraUtc;
        documento.HashSha256 = Convert.ToHexStringLower(SHA256.HashData(contenido));
        documento.FechaAlta = ahora;
        documento.Encontrado = true;
        documento.Paginas = PublicadorPreparacion.PaginasPublicadas;

        if (InformePreparacion.Leer(preparacion.InformeRevisorJson) is { } informe)
            preparacion.CambiarInformeLista(SinLoCorregido(informe, tipo, preparacion.ConCarta).Serializar());

        db.Notas.Add(new Nota
        {
            CandidaturaId = preparacion.CandidaturaId,
            Texto = $"Has corregido a mano {(tipo == TipoDocumento.CV ? "el CV" : "la carta")}: la app ha vuelto a sacar " +
                    $"«{documento.NombreArchivo}» de «{Path.GetFileName(docx)}» y es el que se adjunta.",
            Fecha = ahora,
            Origen = Origen.Agente
        });

        if (p.Envios.FirstOrDefault(e => e.Estado == EstadoEnvio.EsperaTuOk) is { } borrador) ActualizarBorrador(borrador, preparacion);

        try
        {
            await db.SaveChangesAsync(cancelacion);
        }
        catch (DbUpdateConcurrencyException)
        {
            // El PDF ya es el nuevo: al volver a pulsar se guarda su hash.
            throw new ReglaNegocioException(MensajeGuardadoCruzado, CodigosPreparacion.Cambiada);
        }
    }

    /// <summary>
    /// El informe sin los avisos de <paramref name="tipo"/>, que pasa a <see cref="InformePreparacion.Corregidos"/>. Los avisos
    /// sin documento (pueden ser de cualquiera) solo se van cuando ya se han corregido todos los de la preparación: el CV y,
    /// si la lleva, la carta. Se apunta en el informe porque ni la fecha ni el hash del PDF dicen si se corrigió a mano.
    /// </summary>
    private static InformePreparacion SinLoCorregido(InformePreparacion informe, TipoDocumento tipo, bool conCarta)
    {
        var corregidos = (informe.Corregidos ?? []).Append(tipo).Distinct().ToList();
        var todos = corregidos.Contains(TipoDocumento.CV) && (!conCarta || corregidos.Contains(TipoDocumento.Carta));
        return informe with
        {
            RevisarAMano = [.. informe.RevisarAMano.Where(a => a.Documento != tipo && (a.Documento is not null || !todos))],
            Corregidos = corregidos
        };
    }

    /// <summary>
    /// Vuelve a leer los adjuntos del borrador (los mismos que llevaba) para que su resumen sea el del PDF nuevo. Si no se
    /// puede, se queda como está: al enviarlo, su resumen ya no coincide y se pide revisarlo.
    /// </summary>
    private void ActualizarBorrador(Envio borrador, Preparacion preparacion)
    {
        if (borrador.PreparacionId != preparacion.Id) return;
        try
        {
            var elegidos = borrador.LeerAdjuntos().Select(a => a.DocumentoId).ToList();
            var adjuntos = lector.Leer(preparacion, preparacion.Candidatura.Documentos, elegidos).Select(a => a.Adjunto).ToList();
            borrador.CambiarAdjuntos(adjuntos);
        }
        catch (Exception error) when (error is ReglaNegocioException or ValidacionException)
        {
            log.LogWarning("No se han podido volver a leer los adjuntos del borrador {Id} tras corregir un documento.", borrador.Id);
        }
    }

    /// <summary>Deja <paramref name="contenido"/> en <paramref name="destino"/>: primero en un temporal al lado y luego lo mueve encima.</summary>
    private void Sustituir(string destino, string rutaRelativa, byte[] contenido)
    {
        // Antes y después de escribir: la foto de un Rastreo en marcha no lo toma por ajeno si tiene justo este contenido.
        var hash = EscriturasDeLaApp.Hash(contenido);
        escrituras?.Apuntar(rutaRelativa, hash);
        var temporal = $"{destino}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temporal, contenido);
            File.Move(temporal, destino, overwrite: true);
            escrituras?.Apuntar(rutaRelativa, hash);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("No se ha podido sustituir un PDF corregido ({Fallo}).", DatosEnLog.Fallo(error));
            try
            {
                File.Delete(temporal);
            }
            catch (Exception borrado) when (borrado is IOException or UnauthorizedAccessException)
            {
                // Queda el temporal: no tapa el error.
            }
            throw new ReglaNegocioException(MensajeNoSeSustituye, CodigosPreparacion.NoCorregible);
        }
    }
}
