using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Services;

/// <summary>
/// Envíos de candidaturas por correo (F9, apartado 2.4 del plan): crear el borrador con la vista previa, cambiarlo,
/// descartarlo, verlo, enviarlo (<see cref="ConfirmarAsync"/>) y, si no se sabe si salió, decirlo. Los métodos devuelven
/// null si la candidatura o el envío no existen (404); los datos que no valen lanzan <see cref="ValidacionException"/> (400) y lo que no se puede,
/// <see cref="ReglaNegocioException"/> con su <see cref="CodigosEnvio"/> (409). La cuenta «De» la pone siempre el servidor:
/// la conectada al crear o al editar, o "" si no hay ninguna.
/// </summary>
public sealed class EnviosService(IDbContextFactory<AppDbContext> factory, IClock reloj, IConexionCorreo conexion,
    LectorAdjuntos lector, OpcionesCorreo opciones, IEnviadorCorreo enviador, GuardiaEnvios guardia, IExportadorRadar exportador,
    GuardiaCola guardiaCola, IBotonCorregir botonCorregir, ILectorCurriculum curriculum, ILogger<EnviosService> log)
{
    public const string CampoCanal = "canal";

    /// <summary>Veces que se intenta descartar si otra petición cambia el envío entre medias.</summary>
    private const int IntentosCancelar = 3;

    /// <summary>Veces que se intenta guardar cómo ha acabado un envío si otra petición cambia la candidatura entre medias.</summary>
    private const int IntentosGuardar = 3;

    public const string MensajeSinCanal = "Falta el canal del envío.";
    public const string MensajeCanalNoPermitido =
        "Esta candidatura no se puede enviar por ese canal: elige el correo, el previsto en la preparación o el del enlace de la oferta.";
    public const string MensajeOfertaCerrada =
        "Según el último análisis, la oferta ya no admite candidaturas. Si sigue abierta, pulsa «Enviar por el portal igualmente».";
    public const string MensajeResumenCambiadoPortal =
        "La hoja ha cambiado en otra pestaña o en la carpeta, y ya la ves al día. Si ya la has enviado, vuelve a pulsar «Ya la he enviado».";
    public const string AvisoCvCambiado = "El CV ha cambiado desde que se revisó. Ábrelo y míralo antes de enviarlo.";
    public const string AvisoCartaCambiada = "La carta ha cambiado desde que se revisó. Ábrela y mírala antes de enviarla.";
    /// <summary>La línea que añade a la nota «Ya la he enviado» con un PDF distinto del revisado (D61).</summary>
    public const string NotaPdfCambiado = "Un PDF había cambiado desde la revisión.";
    public const string AvisoOfertaCerrada = "La oferta parece cerrada según el último análisis: compruébalo antes de solicitar.";
    public const string AvisoSinTextoCarta = "No se ha podido sacar el texto de la carta: cópialo de su Word o del PDF.";
    public const string MensajeSinHoja = "Este envío es por correo: no tiene hoja de solicitud.";
    public const string MensajeResumenCambiado =
        "El correo ha cambiado desde que abriste la vista previa (en otra pestaña o un PDF en el disco): vuelve a cargarla.";
    /// <summary>
    /// El aviso del borrador con algo que el revisor pide corregir a mano. Este correo solo adjunta el PDF revisado
    /// (<see cref="CodigosEnvio.AdjuntoCambiado"/>): tras corregir el Word, «Ya lo he corregido»
    /// (<see cref="DocumentoCorregidoService"/>) vuelve a sacar el PDF y lo deja como el revisado. Sin ese botón
    /// (<paramref name="conBotonCorregir"/> false: la demo, el móvil o los agentes apagados; <see cref="IBotonCorregir"/>), lo
    /// mismo que el front (<c>textoRevisarAMano</c>): o se envía por su cuenta o se pulsa desde el PC con los agentes encendidos,
    /// que vale para los tres casos.
    /// </summary>
    public static string TextoAvisoAMano(AvisoAMano aviso, bool conBotonCorregir) =>
        $"El revisor ha visto esto en partes que la app no cambia: {aviso.Frase().TrimEnd('.', ' ')}. Cierra esta ventana, " +
        (conBotonCorregir
            ? "corrígelo en el Word, guárdalo y pulsa «Ya lo he corregido» en la ficha."
            : "corrígelo en el Word, guárdalo y envíalo por tu cuenta, o pulsa «Ya lo he corregido» en la ficha desde el PC " +
              "con los agentes encendidos.");
    public const string AvisoSoloACuentaConectada =
        "Modo prueba: de momento solo se puede enviar a tu propia cuenta de correo.";
    public const string MensajeDestinoNoPermitido =
        "Modo prueba: de momento solo se puede enviar a tu propia cuenta de correo, y este correo va a otra dirección.";
    public const string MotivoRechazado = "Outlook no ha aceptado el correo: no ha salido.";
    public const string MotivoDesconocido = "No se sabe si el correo ha salido: míralo en Enviados de Outlook antes de volver a enviarlo.";
    public const string MotivoAceptadoSinAnotar =
        "Outlook aceptó el correo, pero no se ha podido anotar en la ficha: compruébalo en Enviados de Outlook y pulsa «Sí, salió».";
    /// <summary>El comentario del paso a Enviada en el historial de la candidatura.</summary>
    public const string ComentarioEnviada = "Enviada por correo desde RadarEmpleo";

    /// <summary>
    /// Por <c>Correo</c>, crea el borrador en EsperaTuOk: los PDF de la última preparación Lista, el destino del último envío a
    /// la misma empresa (o el de la preparación, o vacío) y el asunto y el cuerpo de <see cref="PlantillaCorreo"/>. Por un
    /// portal, la solicitud en LoTerminasTu con el enlace de la candidatura y los mismos PDF (F10a): Eduardo la envía él. Si
    /// solo falla la carta, va el CV y la respuesta lleva un aviso de por qué (<see cref="LectorAdjuntos.LeerParaBorrador"/>).
    /// Null si la candidatura no existe.
    /// </summary>
    /// <exception cref="ValidacionException">Sin canal o con uno que no se ofrece (<see cref="CanalesAsync"/>), o el enlace de la oferta no vale para un portal (campo <c>enlace</c>).</exception>
    /// <exception cref="ReglaNegocioException">Los de <see cref="ReglasEnvio.Comprobar"/> (<see cref="CodigosEnvio.Activo"/>
    /// con <c>envioActivoId</c>…), por un portal con la
    /// oferta cerrada según el último análisis y sin <see cref="CrearEnvioRequest.UsarIgualmente"/>
    /// (<see cref="CodigosPreparacion.OfertaCerrada"/>) y lo que falle con el CV (<see cref="LectorAdjuntos.Leer"/>).</exception>
    public async Task<EnvioDto?> CrearAsync(int candidaturaId, CrearEnvioRequest peticion, CancellationToken cancelacion = default)
    {
        if (peticion.Canal is not { } canal || !Enum.IsDefined(canal)) throw new ValidacionException(MensajeSinCanal, CampoCanal);
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var candidatura = await db.Candidaturas.AsNoTracking().Include(c => c.Empresa).Include(c => c.Documentos)
            .FirstOrDefaultAsync(c => c.Id == candidaturaId, cancelacion);
        if (candidatura is null) return null;

        var preparaciones = await db.Preparaciones.AsNoTracking().Where(p => p.CandidaturaId == candidaturaId).ToListAsync(cancelacion);
        var envios = await db.Envios.AsNoTracking().Where(e => e.CandidaturaId == candidaturaId).ToListAsync(cancelacion);
        var preparacion = ReglasEnvio.Comprobar(candidatura, preparaciones, envios);
        if (!Permitidos(preparacion, candidatura).Contains(canal)) throw new ValidacionException(MensajeCanalNoPermitido, CampoCanal);
        if (canal != CanalEnvio.Correo && !peticion.UsarIgualmente && await OfertaCerradaAsync(db, candidaturaId, cancelacion))
            throw new ReglaNegocioException(MensajeOfertaCerrada, CodigosPreparacion.OfertaCerrada);
        var (adjuntos, avisoCarta) = lector.LeerParaBorrador(preparacion, candidatura.Documentos);

        Envio envio;
        if (canal == CanalEnvio.Correo)
        {
            var (de, nombre) = CuentaConectada();
            var correo = PlantillaCorreo.Proponer(candidatura.Puesto, candidatura.Empresa.Nombre, nombre,
                conCarta: adjuntos.Any(a => a.Tipo == TipoDocumento.Carta));
            envio = Envio.Nuevo(candidaturaId, preparacion.Id, de, await DestinoPropuestoAsync(db, candidatura, preparacion, cancelacion),
                correo.Asunto, correo.Cuerpo, adjuntos.Select(a => a.Adjunto).ToList(), reloj.AhoraUtc);
        }
        else
        {
            envio = Envio.NuevoPorPortal(candidaturaId, preparacion.Id, canal, candidatura.Enlace,
                adjuntos.Select(a => a.Adjunto).ToList(), reloj.AhoraUtc);
        }
        db.Envios.Add(envio);
        try
        {
            await db.SaveChangesAsync(cancelacion);
        }
        catch (DbUpdateException error) when (ErroresBaseDatos.EsViolacionUnica(error, out _))
        {
            // Otra petición ha creado el suyo entre medias (doble clic, otra pestaña): es el que se abre.
            db.ChangeTracker.Clear();
            var otros = await db.Envios.AsNoTracking().Where(e => e.CandidaturaId == candidaturaId).ToListAsync(cancelacion);
            ReglasEnvio.Comprobar(candidatura, preparaciones, otros);
            // El otro ya no ocupa (se ha descartado justo después): sigue siendo que no se ha podido crear este.
            throw new ReglaNegocioException(canal == CanalEnvio.Correo ? ReglasEnvio.MensajeActivo : ReglasEnvio.MensajeActivoPortal,
                CodigosEnvio.Activo);
        }
        return await ADtoAsync(db, envio, cancelacion, avisoCarta);
    }

    /// <summary>
    /// Los canales que se ofrecen para enviar la candidatura: el previsto de su última preparación Lista (null si no hay
    /// ninguna), el sugerido por el enlace de la oferta y los que se admiten al crear (esos dos y siempre el correo). Null si
    /// la candidatura no existe.
    /// </summary>
    public async Task<CanalesEnvioDto?> CanalesAsync(int candidaturaId, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var candidatura = await db.Candidaturas.AsNoTracking().FirstOrDefaultAsync(c => c.Id == candidaturaId, cancelacion);
        if (candidatura is null) return null;
        var lista = await db.Preparaciones.AsNoTracking()
            .Where(p => p.CandidaturaId == candidaturaId && p.Estado == EstadoPreparacion.Lista)
            .OrderByDescending(p => p.FechaEstado).ThenByDescending(p => p.Id).FirstOrDefaultAsync(cancelacion);
        var sugerido = ReglasEnvio.CanalSugerido(candidatura);
        return new CanalesEnvioDto(lista is null ? null : ReglasEnvio.CanalDe(lista), sugerido,
            lista is null ? [CanalEnvio.Correo, sugerido] : Permitidos(lista, candidatura));
    }

    /// <summary>El previsto de la preparación, el sugerido por el enlace y el correo, sin repetir y en el orden de <see cref="CanalEnvio"/>.</summary>
    private static List<CanalEnvio> Permitidos(Preparacion preparacion, Candidatura candidatura) =>
        new[] { CanalEnvio.Correo, ReglasEnvio.CanalDe(preparacion), ReglasEnvio.CanalSugerido(candidatura) }.Distinct().Order().ToList();

    /// <summary>¿Dice el último análisis del encaje de la candidatura que la oferta está cerrada? (No descarga nada.)</summary>
    private static async Task<bool> OfertaCerradaAsync(AppDbContext db, int candidaturaId, CancellationToken cancelacion) =>
        await AgentesService.UltimoAnalisisAsync(db, candidaturaId, cancelacion) is { } analisis
        && AgentesService.EstadoOfertaDe(analisis) == EstadoOferta.Cerrada;

    /// <summary>
    /// «Ya la he enviado» de una solicitud por portal: LoTerminasTu → Enviada con el texto pegado (o «La enviaste tú por …»), la
    /// candidatura en Enviada (origen Manual: la envió él) con su seguimiento y una nota, y <c>envios.md</c> regenerado.
    /// Repetirlo con el mismo resumen (doble clic) devuelve cómo está sin tocar nada. Un PDF que ha cambiado desde la revisión
    /// no lo impide (D61: la app no envía nada, solo apunta lo que Eduardo ya ha hecho; la hoja ya se lo avisó): la nota lo
    /// dice (<see cref="NotaPdfCambiado"/>). Null si no existe.
    /// <para>
    /// No exige que la candidatura siga en Preparada (el correo sí, en <see cref="ConfirmarAsync"/>): aquí la app no manda
    /// nada, solo apunta lo que Eduardo ya ha hecho en el portal, y negarse dejaría la solicitud pendiente aunque ya haya
    /// salido. Si la candidatura ya no puede pasar a Enviada (la ha movido a otro estado entre medias), queda como está y
    /// solo se añade la nota (<see cref="AnotarEnviada"/>).
    /// </para>
    /// </summary>
    /// <exception cref="ValidacionException">El texto no vale (campo <c>textoConfirmacion</c>).</exception>
    /// <exception cref="ReglaNegocioException"><see cref="CodigosEnvio.NoConfirmable"/> (no está pendiente) o
    /// <see cref="CodigosEnvio.ResumenCambiado"/> (la hoja que se veía es vieja): sigue como estaba.</exception>
    public Task<EnvioDto?> YaLaHeEnviadoAsync(int id, YaLaHeEnviadoRequest peticion, CancellationToken cancelacion = default) =>
        GuardarCambioAsync(id, async (db, envio, ahora) =>
        {
            if (envio.Canal != CanalEnvio.Correo && envio.EsConfirmacionRepetida(peticion.HashResumen)) return false;
            if (!envio.PuedeDecirQueLaEnviaste)
                throw new ReglaNegocioException(Envio.MensajeNoPendientePortal, CodigosEnvio.NoConfirmable);
            if (!string.Equals(envio.HashResumen, peticion.HashResumen, StringComparison.OrdinalIgnoreCase))
                throw new ReglaNegocioException(MensajeResumenCambiadoPortal, CodigosEnvio.ResumenCambiado);
            var pdfCambiado = false;
            try
            {
                await ReleerAdjuntosAsync(db, envio, cancelacion);
            }
            catch (ReglaNegocioException)
            {
                pdfCambiado = true;
            }
            envio.YaLaHeEnviado(peticion.TextoConfirmacion, ahora);
            await AnotarEnviadaAsync(db, envio, ahora, pdfCambiado);
            return true;
        }, exportar: true, cancelacion);

    /// <summary>
    /// Cambia el borrador (para, asunto, cuerpo y si va la carta), con la cuenta conectada ahora en «De» y los PDF releídos,
    /// y devuelve el resumen nuevo. Null si no existe.
    /// </summary>
    /// <exception cref="ValidacionException">Un campo no vale (<c>para</c>, <c>asunto</c>, <c>cuerpo</c>, <c>adjuntosIds</c>).</exception>
    /// <exception cref="ReglaNegocioException">No está en EsperaTuOk (<see cref="CodigosEnvio.NoEditable"/>), el resumen no es
    /// el actual (<see cref="CodigosEnvio.ResumenCambiado"/>), su preparación ya no está Lista o no es de su candidatura
    /// (<see cref="CodigosEnvio.SinPreparacionLista"/>) o los de <see cref="LectorAdjuntos.Leer"/>.</exception>
    public async Task<EnvioDto?> EditarAsync(int id, EditarCorreoEnvioRequest peticion, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        if (await db.Envios.FirstOrDefaultAsync(e => e.Id == id, cancelacion) is not { } envio) return null;
        if (!envio.PuedeEditar) throw new ReglaNegocioException(Envio.MensajeNoEditable, CodigosEnvio.NoEditable);
        if (!string.Equals(envio.HashResumen, peticion.HashResumen, StringComparison.OrdinalIgnoreCase))
            throw new ReglaNegocioException(MensajeResumenCambiado, CodigosEnvio.ResumenCambiado);
        if (peticion.AdjuntosIds is null) throw new ValidacionException("Faltan los adjuntos.", LectorAdjuntos.CampoAdjuntos);

        var preparacion = await PreparacionDelEnvioAsync(db, envio, cancelacion);
        var documentos = await db.Documentos.AsNoTracking().Where(d => d.CandidaturaId == envio.CandidaturaId).ToListAsync(cancelacion);
        var adjuntos = lector.Leer(preparacion, documentos, peticion.AdjuntosIds.Distinct().ToList());
        envio.EditarCorreo(CuentaConectada().Cuenta, peticion.Para, peticion.Asunto, peticion.Cuerpo,
            adjuntos.Select(a => a.Adjunto).ToList());
        await GuardarEdicionAsync(db, envio, cancelacion);
        return await ADtoAsync(db, envio, cancelacion);
    }

    /// <summary>
    /// Descarta el borrador (EsperaTuOk → Cancelada): deja de ocupar y se puede preparar otro. Solo eso: decir que uno sin
    /// confirmar no salió es otra operación, para que un «Descartar borrador» con datos viejos nunca lo marque. Null si no existe.
    /// </summary>
    /// <exception cref="ReglaNegocioException">En cualquier otro estado (<see cref="CodigosEnvio.NoEditable"/>), también si
    /// ha dejado de ser un borrador entre medias, sin tocar nada. Si solo se ha editado entre medias, se descarta igual.</exception>
    public async Task<EnvioDto?> CancelarAsync(int id, CancellationToken cancelacion = default)
    {
        for (var intento = 1; ; intento++)
        {
            await using var db = await factory.CreateDbContextAsync(cancelacion);
            if (await db.Envios.FirstOrDefaultAsync(e => e.Id == id, cancelacion) is not { } envio) return null;
            envio.Cancelar(reloj.AhoraUtc);
            try
            {
                await db.SaveChangesAsync(cancelacion);
            }
            catch (DbUpdateConcurrencyException) when (intento < IntentosCancelar)
            {
                // Otra petición lo ha cambiado: se vuelve a leer y se mira otra vez si se puede.
                continue;
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new ReglaNegocioException(Envio.MensajeNoEditable, CodigosEnvio.NoEditable);
            }
            return await ADtoAsync(db, envio, cancelacion);
        }
    }

    /// <summary>
    /// «Enviar correo»: manda el borrador por la cuenta conectada, uno a la vez en todo el proceso (<see cref="GuardiaEnvios"/>).
    /// Repetir con el mismo resumen uno que ya se está enviando, salió o quedó sin confirmar (doble clic, reintento del
    /// navegador) devuelve su estado sin mandar nada. Antes de tocar el estado relee los PDF y comprueba el resumen, el
    /// destino y el token. Según conteste Outlook: Enviada (con la candidatura en Enviada, su seguimiento y una nota),
    /// otra vez EsperaTuOk con el <see cref="Envio.Error"/> (seguro que no salió) o SinConfirmar. Null si no existe.
    /// </summary>
    /// <exception cref="ValidacionException">Sin destino (campo <c>para</c>).</exception>
    /// <exception cref="ReglaNegocioException"><see cref="CodigosEnvio.NoConfirmable"/>, <see cref="CodigosEnvio.ResumenCambiado"/>,
    /// <see cref="CodigosEnvio.AdjuntoCambiado"/> y los demás de <see cref="LectorAdjuntos.Leer"/>,
    /// <see cref="CodigosEnvio.SinPreparacionLista"/>, <see cref="CodigosEnvio.CandidaturaNoPreparada"/> (la candidatura ya no
    /// está en Preparada), <see cref="CodigosEnvio.DestinoNoPermitido"/>,
    /// <see cref="CodigosCorreo.NoConectado"/> o <see cref="CodigosEnvio.CuentaCambiada"/>: en todos sigue como estaba.</exception>
    public async Task<EnvioDto?> ConfirmarAsync(int id, string? hashResumen, CancellationToken cancelacion = default)
    {
        using var turno = await guardia.EntrarAsync(cancelacion);
        MensajeCorreo mensaje;
        TokenCorreo token;
        await using (var db = await factory.CreateDbContextAsync(cancelacion))
        {
            if (await db.Envios.FirstOrDefaultAsync(e => e.Id == id, cancelacion) is not { } envio) return null;
            if (envio.EsConfirmacionRepetida(hashResumen)) return await ADtoAsync(db, envio, cancelacion);
            if (!envio.PuedeConfirmar) throw new ReglaNegocioException(Envio.MensajeNoConfirmable, CodigosEnvio.NoConfirmable);
            if (!string.Equals(envio.HashResumen, hashResumen, StringComparison.OrdinalIgnoreCase))
                throw new ReglaNegocioException(MensajeResumenCambiado, CodigosEnvio.ResumenCambiado);

            // Con el borrador abierto, la candidatura ha podido pasar a otro estado (descartada, a Entrevista…).
            var estadoCandidatura = await db.Candidaturas.Where(c => c.Id == envio.CandidaturaId).Select(c => c.Estado)
                .FirstAsync(cancelacion);
            if (estadoCandidatura != EstadoCandidatura.Preparada)
                throw new ReglaNegocioException(ReglasEnvio.MensajeYaNoPreparada, CodigosEnvio.CandidaturaNoPreparada);

            var adjuntos = await ReleerAdjuntosAsync(db, envio, cancelacion);
            ValidacionCorreo.Destino(envio.Destino, obligatoria: true);
            // Tras EmpezarEnvio la cuenta del token es CuentaRemitente: comparar con ella basta. Sin cuenta en la vista previa,
            // lo dice el paso siguiente (CorreoNoConectado o CuentaCambiada).
            if (opciones.SoloACuentaConectada && envio.CuentaRemitente.Length > 0 && envio.Destino != envio.CuentaRemitente)
                throw new ReglaNegocioException(MensajeDestinoNoPermitido, CodigosEnvio.DestinoNoPermitido);

            token = await conexion.TokenAsync(cancelacion);
            envio.EmpezarEnvio(token.Cuenta, reloj.AhoraUtc);
            try
            {
                await db.SaveChangesAsync(cancelacion);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Otra API (o una edición en otra pestaña) lo ha cambiado entre medias: no se manda nada.
                db.ChangeTracker.Clear();
                var actual = await db.Envios.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, cancelacion);
                if (actual is null) return null;
                if (actual.EsConfirmacionRepetida(hashResumen)) return await ADtoAsync(db, actual, cancelacion);
                if (actual.PuedeConfirmar) throw new ReglaNegocioException(MensajeResumenCambiado, CodigosEnvio.ResumenCambiado);
                throw new ReglaNegocioException(Envio.MensajeNoConfirmable, CodigosEnvio.NoConfirmable);
            }
            mensaje = new MensajeCorreo(envio.Id, envio.Destino, envio.Asunto, envio.Cuerpo,
                adjuntos.Select(a => new AdjuntoCorreo(a.Adjunto.Nombre, a.Contenido)).ToList());
            log.LogInformation("Envío {EnvioId}: enviando a {Destino} con {Adjuntos} adjuntos.", id, DatosEnLog.Correo(envio.Destino),
                adjuntos.Count);
        }

        // Desde aquí, aunque el navegador se vaya, se termina: el enviador tiene su propio tiempo máximo.
        ResultadoEnvioCorreo resultado;
        try
        {
            resultado = await enviador.EnviarAsync(mensaje, token.TokenAcceso, CancellationToken.None);
        }
        catch (Exception error)
        {
            log.LogError("Envío {EnvioId}: fallo inesperado al enviar ({Fallo}).", id, DatosEnLog.Fallo(error));
            resultado = ResultadoEnvioCorreo.Desconocido(MotivoDesconocido);
        }
        // Outlook no acepta el token (401): seguir «Conectado» haría fallar igual el siguiente; Ajustes dice que hay que reconectar.
        if (resultado.Reconectar) conexion.Caducar(token);

        // Antes de guardar: si el guardado falla, el log dice igualmente cómo acabó.
        log.LogInformation("Envío {EnvioId}: Outlook ha contestado {Desenlace} (HTTP {Codigo}, request-id {IdPeticion}).", id,
            resultado.Desenlace, resultado.CodigoHttp, resultado.IdPeticion);
        EnvioDto? dto;
        try
        {
            dto = await GuardarDesenlaceAsync(id, resultado);
        }
        catch (Exception error) when (resultado.Desenlace == DesenlaceEnvio.Aceptado && error is DbUpdateException or DbException)
        {
            log.LogError("Envío {EnvioId}: Outlook lo aceptó, pero no se ha podido anotar en la ficha ({Fallo}): se guarda solo el envío.",
                id, DatosEnLog.Fallo(error));
            dto = await GuardarAceptadoSinFichaAsync(id);
        }
        log.LogInformation("Envío {EnvioId}: queda {Estado}.", id, dto?.Estado);
        return dto;
    }

    /// <summary>Lo que ha contestado Outlook, en el envío y, si salió, en la ficha.</summary>
    private Task<EnvioDto?> GuardarDesenlaceAsync(int id, ResultadoEnvioCorreo resultado) =>
        GuardarCambioAsync(id, async (db, envio, ahora) =>
        {
            if (resultado.Desenlace == DesenlaceEnvio.Aceptado && envio is { Estado: EstadoEnvio.SinConfirmar, Error: Envio.MensajeInterrumpido })
            {
                // Otra API con la misma BD lo ha dado por cortado al arrancar mientras salía: Outlook dice que salió.
                envio.ConfirmarQueSalio(ahora, Envio.TextoAceptado);
                await AnotarEnviadaAsync(db, envio, ahora);
                return true;
            }
            if (envio.Estado != EstadoEnvio.Enviando)
            {
                log.LogWarning("Envío {EnvioId}: ha pasado a {Estado} mientras se enviaba; se deja como está.", id, envio.Estado);
                return false;
            }
            switch (resultado.Desenlace)
            {
                case DesenlaceEnvio.Aceptado:
                    envio.MarcarEnviada(ahora);
                    await AnotarEnviadaAsync(db, envio, ahora);
                    break;
                case DesenlaceEnvio.Rechazado:
                    envio.Rechazar(resultado.Motivo ?? MotivoRechazado, ahora);
                    break;
                default:
                    envio.DejarSinConfirmar(resultado.Motivo ?? MotivoDesconocido, ahora);
                    break;
            }
            return true;
        }, exportar: resultado.Desenlace != DesenlaceEnvio.Rechazado, CancellationToken.None);

    /// <summary>
    /// Outlook lo aceptó pero no se ha podido guardar con la ficha: se guarda solo el envío como Enviada, con
    /// <see cref="Envio.AvisoSinAnotarEnFicha"/> para que Eduardo lo anote a mano, y, si tampoco se
    /// puede, sin confirmar con <see cref="MotivoAceptadoSinAnotar"/>. Nunca se queda en Enviando: al arrancar diría «la app
    /// se cerró» y un «No salió» dejaría mandarlo otra vez.
    /// </summary>
    private async Task<EnvioDto?> GuardarAceptadoSinFichaAsync(int id)
    {
        try
        {
            return await GuardarSoloElEnvioAsync(id, (envio, ahora) => envio.MarcarEnviada(ahora, Envio.AvisoSinAnotarEnFicha));
        }
        catch (Exception error) when (error is DbUpdateException or DbException)
        {
            log.LogError("Envío {EnvioId}: tampoco se ha podido marcar como enviado ({Fallo}): queda sin confirmar.", id,
                DatosEnLog.Fallo(error));
            return await GuardarSoloElEnvioAsync(id, (envio, ahora) => envio.DejarSinConfirmar(MotivoAceptadoSinAnotar, ahora));
        }
    }

    private Task<EnvioDto?> GuardarSoloElEnvioAsync(int id, Action<Envio, DateTime> cambio) =>
        GuardarCambioAsync(id, (_, envio, ahora) =>
        {
            if (envio.Estado != EstadoEnvio.Enviando) return Task.FromResult(false);
            cambio(envio, ahora);
            return Task.FromResult(true);
        }, exportar: true, CancellationToken.None);

    /// <summary>
    /// «Sí, salió» de uno sin confirmar: pasa a Enviada, con la candidatura en Enviada, su seguimiento y la nota, como si
    /// Outlook lo hubiera aceptado. Null si no existe.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No está sin confirmar (<see cref="CodigosEnvio.NoConfirmable"/>), sin tocar nada.</exception>
    public Task<EnvioDto?> YaEnviadaAsync(int id, CancellationToken cancelacion = default) =>
        GuardarCambioAsync(id, async (db, envio, ahora) =>
        {
            envio.ConfirmarQueSalio(ahora);
            await AnotarEnviadaAsync(db, envio, ahora);
            return true;
        }, exportar: true, cancelacion);

    /// <summary>«No salió» de uno sin confirmar: pasa a Fallido y deja preparar otro. Null si no existe.</summary>
    /// <exception cref="ReglaNegocioException">No está sin confirmar (<see cref="CodigosEnvio.NoConfirmable"/>), sin tocar nada.</exception>
    public Task<EnvioDto?> NoSalioAsync(int id, CancellationToken cancelacion = default) =>
        GuardarCambioAsync(id, (_, envio, ahora) =>
        {
            envio.ConfirmarQueNoSalio(ahora);
            return Task.FromResult(true);
        }, exportar: true, cancelacion);

    /// <summary>
    /// Al arrancar la API: los que se estaban enviando cuando se cerró quedan sin confirmar
    /// (<see cref="Envio.MensajeInterrumpido"/>), y si hay alguno se regenera el radar. Devuelve cuántos. Solo si esta API
    /// lleva la BD (<see cref="GuardiaCola"/>, la exclusión que también toma la cola de agentes): si otra está en marcha
    /// con la misma, lo suyo puede estar saliendo ahora y no se toca nada.
    /// </summary>
    public async Task<int> RecuperarAsync(CancellationToken cancelacion = default)
    {
        if (!guardiaCola.Intentar())
        {
            log.LogWarning("No se revisan los correos a medias: {Motivo}", guardiaCola.Motivo);
            return 0;
        }
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var cortados = await db.Envios.Where(e => e.Estado == EstadoEnvio.Enviando).ToListAsync(cancelacion);
        if (cortados.Count == 0) return 0;
        var ahora = reloj.AhoraUtc;
        foreach (var envio in cortados) envio.DejarSinConfirmar(Envio.MensajeInterrumpido, ahora);
        await db.SaveChangesAsync(cancelacion);
        log.LogWarning("Al arrancar han quedado sin confirmar {Numero} correos que se estaban enviando.", cortados.Count);
        await exportador.ExportarAsync();
        return cortados.Count;
    }

    /// <summary>
    /// La hoja de una solicitud por portal: el enlace, los PDF, la carta sin formato (de su .docx), las respuestas habituales
    /// y los avisos del envío, más «la oferta parece cerrada» si lo dice el último análisis y, los primeros, si el CV o la
    /// carta del disco ya no son los revisados. Null si no existe.
    /// </summary>
    /// <exception cref="ReglaNegocioException">El envío es por correo (<see cref="CodigosEnvio.NoEsPortal"/>).</exception>
    public async Task<HojaSolicitudDto?> HojaAsync(int id, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        if (await db.Envios.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, cancelacion) is not { } envio) return null;
        if (envio.Canal == CanalEnvio.Correo) throw new ReglaNegocioException(MensajeSinHoja, CodigosEnvio.NoEsPortal);
        var dto = await ADtoAsync(db, envio, cancelacion);
        var avisos = dto.Avisos.ToList();
        if (await OfertaCerradaAsync(db, envio.CandidaturaId, cancelacion)) avisos.Add(AvisoOfertaCerrada);

        var semana = await db.Preparaciones.AsNoTracking()
            .Where(p => p.Id == envio.PreparacionId && p.CandidaturaId == envio.CandidaturaId)
            .Select(p => p.CarpetaSemana).FirstOrDefaultAsync(cancelacion);
        var guardados = envio.LeerAdjuntos();
        var ids = guardados.Select(a => a.DocumentoId).ToList();
        var documentos = await db.Documentos.AsNoTracking()
            .Where(d => d.CandidaturaId == envio.CandidaturaId && ids.Contains(d.Id)).ToListAsync(cancelacion);
        // Lo primero de la hoja: un PDF distinto del revisado se ve antes de subirlo al portal (D61).
        var cambiados = guardados
            .Select(a => (Guardado: a, Documento: documentos.FirstOrDefault(d => d.Id == a.DocumentoId)))
            .Where(x => x.Documento is null || semana is null || !lector.SigueComoSeReviso(x.Documento, semana)
                        || !string.Equals(x.Documento.HashSha256, x.Guardado.Sha256, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Documento?.Tipo == TipoDocumento.Carta ? AvisoCartaCambiada : AvisoCvCambiado)
            .Distinct().ToList();
        avisos.InsertRange(0, cambiados);

        string? textoCarta = null;
        if (dto.Adjuntos.FirstOrDefault(a => a.Tipo == TipoAdjunto.Carta) is { } carta
            && documentos.FirstOrDefault(d => d.Id == carta.DocumentoId) is { } documento)
        {
            textoCarta = semana is null ? null : lector.TextoDocx(documento, semana);
            if (textoCarta is null) avisos.Add(AvisoSinTextoCarta);
        }
        return new HojaSolicitudDto(envio.Id, envio.Canal, envio.Destino, dto.Adjuntos, textoCarta,
            await RespuestasHabitualesAsync(cancelacion), avisos, envio.HashResumen,
            envio.PuedeDecirQueLaEnviaste);
    }

    /// <summary>
    /// Las «Respuestas habituales de formularios» del perfil, para copiarlas en la hoja. Sin perfil (o sin poder leerlo),
    /// ninguna: la hoja sirve igual, y el front ya dice que aún no hay.
    /// </summary>
    private async Task<IReadOnlyList<RespuestaHojaDto>> RespuestasHabitualesAsync(CancellationToken cancelacion)
    {
        try
        {
            var perfil = AnalizadorPerfil.Analizar((await curriculum.LeerPerfilAsync(cancelacion)).Texto);
            return RespuestasHabituales.Leer(perfil.Secciones).Respuestas.Select(r => new RespuestaHojaDto(r.Pregunta, r.Respuesta)).ToList();
        }
        catch (ReglaNegocioException error)
        {
            log.LogInformation("La hoja de solicitud va sin respuestas habituales: {Motivo}", error.Message);
            return [];
        }
    }

    public async Task<EnvioDto?> ObtenerAsync(int id, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        return await db.Envios.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, cancelacion) is { } envio
            ? await ADtoAsync(db, envio, cancelacion)
            : null;
    }

    /// <summary>Los de la candidatura, del más nuevo al más viejo. Null si la candidatura no existe.</summary>
    public async Task<List<EnvioDto>?> ListarAsync(int candidaturaId, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        if (!await db.Candidaturas.AnyAsync(c => c.Id == candidaturaId, cancelacion)) return null;
        var envios = await db.Envios.AsNoTracking().Where(e => e.CandidaturaId == candidaturaId).OrderByDescending(e => e.Id)
            .ToListAsync(cancelacion);
        var dtos = new List<EnvioDto>(envios.Count);
        foreach (var envio in envios) dtos.Add(await ADtoAsync(db, envio, cancelacion));
        return dtos;
    }

    /// <summary>
    /// Los envíos de todas las candidaturas, del último en cambiar de estado al primero. Con <paramref name="desde"/>, los que
    /// han entrado en su estado desde entonces (una fecha sola es desde la medianoche de Madrid:
    /// <see cref="Fechas.InicioFiltroDesde"/>); con <paramref name="estado"/>, solo los que están en él.
    /// </summary>
    public async Task<List<EnvioResumenDto>> ListarTodosAsync(DateTime? desde, EstadoEnvio? estado, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var consulta = db.Envios.AsNoTracking();
        if (estado is { } elEstado) consulta = consulta.Where(e => e.Estado == elEstado);
        if (desde is { } fecha)
        {
            var desdeUtc = Fechas.InicioFiltroDesde(fecha);
            consulta = consulta.Where(e => e.FechaEstado >= desdeUtc);
        }
        return await Resumenes(consulta.OrderByDescending(e => e.FechaEstado).ThenByDescending(e => e.Id)).ToListAsync(cancelacion);
    }

    /// <summary>Cada envío de <paramref name="envios"/> como sale en una lista (<see cref="EnvioResumenDto"/>), en su orden.</summary>
    public static IQueryable<EnvioResumenDto> Resumenes(IQueryable<Envio> envios) =>
        envios.Select(e => new EnvioResumenDto(e.Id, e.CandidaturaId, e.Candidatura.Empresa.Nombre, e.Candidatura.Puesto, e.Canal,
            e.Estado, e.FechaEstado));

    /// <summary>
    /// La preparación de la que salen los adjuntos de <paramref name="envio"/>, siempre de SU candidatura (la clave foránea
    /// no impide que un envío apunte a la preparación de otra) y Lista.
    /// </summary>
    /// <exception cref="ReglaNegocioException"><see cref="CodigosEnvio.SinPreparacionLista"/>.</exception>
    internal static async Task<Preparacion> PreparacionDelEnvioAsync(AppDbContext db, Envio envio, CancellationToken cancelacion) =>
        await db.Preparaciones.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == envio.PreparacionId && p.CandidaturaId == envio.CandidaturaId
                                      && p.Estado == EstadoPreparacion.Lista, cancelacion)
        ?? throw new ReglaNegocioException(ReglasEnvio.MensajeSinPreparacionLista, CodigosEnvio.SinPreparacionLista);

    /// <summary>
    /// Los PDF de <paramref name="envio"/> releídos del disco, comprobando que con ellos el resumen sigue siendo el guardado.
    /// </summary>
    /// <exception cref="ReglaNegocioException"><see cref="CodigosEnvio.ResumenCambiado"/> (un adjunto ya no se puede adjuntar o
    /// el resumen no cuadra), <see cref="CodigosEnvio.SinPreparacionLista"/> o los de <see cref="LectorAdjuntos.Leer"/>.</exception>
    private async Task<IReadOnlyList<AdjuntoLeido>> ReleerAdjuntosAsync(AppDbContext db, Envio envio, CancellationToken cancelacion)
    {
        var preparacion = await PreparacionDelEnvioAsync(db, envio, cancelacion);
        var documentos = await db.Documentos.AsNoTracking().Where(d => d.CandidaturaId == envio.CandidaturaId).ToListAsync(cancelacion);
        IReadOnlyList<AdjuntoLeido> adjuntos;
        try
        {
            adjuntos = lector.Leer(preparacion, documentos, envio.LeerAdjuntos().Select(a => a.DocumentoId).ToList());
        }
        catch (ValidacionException)
        {
            // Un adjunto guardado ya no es de los que se pueden adjuntar (se ha desvinculado): la vista previa está vieja.
            throw new ReglaNegocioException(MensajeResumenCambiado, CodigosEnvio.ResumenCambiado);
        }
        if (envio.CalcularResumen(adjuntos.Select(a => a.Adjunto)) != envio.HashResumen)
            throw new ReglaNegocioException(MensajeResumenCambiado, CodigosEnvio.ResumenCambiado);
        return adjuntos;
    }

    /// <summary>
    /// Lo que pasa en la ficha cuando un correo sale: la candidatura pasa a Enviada en la fecha en que salió
    /// (<see cref="Envio.FechaEnvio"/>, con el seguimiento a <see cref="ReglasEstado.DiasSeguimiento"/> días de ella, o hoy si
    /// eso ya ha pasado (<see cref="ReglasEstado.FechaSeguimiento(DateTime, DateTime)"/>), si no hay otro) si todavía puede, y una nota de ahora con el destino, el asunto y los adjuntos. Se guarda con el envío, en
    /// el mismo <c>SaveChanges</c> (una sola transacción).
    /// </summary>
    private async Task AnotarEnviadaAsync(AppDbContext db, Envio envio, DateTime ahora, bool pdfCambiado = false)
    {
        var candidatura = await db.Candidaturas.Include(c => c.Recordatorios).SingleAsync(c => c.Id == envio.CandidaturaId);
        if (!AnotarEnviada(candidatura, envio, ahora, pdfCambiado))
            log.LogWarning("Envío {EnvioId}: la candidatura {CandidaturaId} ya estaba en {Estado}; se deja como está.",
                envio.Id, candidatura.Id, candidatura.Estado);
    }

    /// <summary>
    /// Lo de <see cref="AnotarEnviadaAsync"/> sobre <paramref name="candidatura"/> (con sus recordatorios cargados), sin BD:
    /// también lo usa el sembrador de la demo. False si la candidatura ya no podía pasar a Enviada (entonces solo va la nota).
    /// </summary>
    internal static bool AnotarEnviada(Candidatura candidatura, Envio envio, DateTime ahora, bool pdfCambiado = false)
    {
        var anotada = candidatura.PuedePasarA(EstadoCandidatura.Enviada);
        if (anotada)
        {
            var salio = envio.FechaEnvio ?? ahora;
            // Por un portal la envía Eduardo (Manual); por correo, la app.
            var cambio = envio.Canal == CanalEnvio.Correo
                ? candidatura.CambiarEstado(EstadoCandidatura.Enviada, salio, Origen.Agente, comentario: ComentarioEnviada)
                : candidatura.CambiarEstado(EstadoCandidatura.Enviada, salio, Origen.Manual, comentario: ComentarioPortal(envio.Canal));
            // Confirmado más de una semana después de salir: el seguimiento, hoy y no ya vencido.
            if (cambio.SeguimientoCreado is { } seguimiento) seguimiento.FechaHora = ReglasEstado.FechaSeguimiento(salio, ahora);
        }
        candidatura.Notas.Add(new Nota { CandidaturaId = candidatura.Id, Texto = NotaEnviada(envio, pdfCambiado), Fecha = ahora, Origen = Origen.Agente });
        return anotada;
    }

    /// <summary>
    /// «Correo enviado desde RadarEmpleo. Outlook aceptó el correo.» con el destino, el asunto y los adjuntos; por un portal,
    /// «Enviada por LinkedIn (la enviaste tú desde RadarEmpleo).» con el texto de confirmación, el enlace y los adjuntos.
    /// </summary>
    public static string NotaEnviada(Envio envio, bool pdfCambiado = false) => envio.Canal == CanalEnvio.Correo
        ? $"Correo enviado desde RadarEmpleo. {envio.TextoConfirmacion}\nPara: {envio.Destino}\nAsunto: {envio.Asunto}\n" +
          $"Adjuntos: {string.Join(", ", envio.LeerAdjuntos().Select(a => a.Nombre))}"
        : $"{ComentarioPortal(envio.Canal)}.\nConfirmación: {envio.TextoConfirmacion}\nEnlace: {envio.Destino}\n" +
          $"Adjuntos: {string.Join(", ", envio.LeerAdjuntos().Select(a => a.Nombre))}" + (pdfCambiado ? $"\n{NotaPdfCambiado}" : "");

    /// <summary>«Enviada por LinkedIn (la enviaste tú desde RadarEmpleo)»: el comentario del historial de una por portal.</summary>
    public static string ComentarioPortal(CanalEnvio canal) => $"Enviada por {Envio.NombrePortal(canal)} (la enviaste tú desde RadarEmpleo)";

    /// <summary>
    /// Lee el envío, le aplica <paramref name="cambio"/> (que devuelve false si no hay nada que guardar) y lo guarda con lo
    /// que toque de la candidatura en un solo <c>SaveChanges</c>, que es una transacción. Si otra petición cambia el envío o
    /// la candidatura entre medias, vuelve a leer y lo intenta otra vez. Después, fuera de la transacción y si
    /// <paramref name="exportar"/>, regenera el radar (<c>envios.md</c> enseña las Enviada y las SinConfirmar). Null si no existe.
    /// </summary>
    private async Task<EnvioDto?> GuardarCambioAsync(int id, Func<AppDbContext, Envio, DateTime, Task<bool>> cambio, bool exportar,
        CancellationToken cancelacion)
    {
        for (var intento = 1; ; intento++)
        {
            await using var db = await factory.CreateDbContextAsync(cancelacion);
            if (await db.Envios.FirstOrDefaultAsync(e => e.Id == id, cancelacion) is not { } envio) return null;
            if (!await cambio(db, envio, reloj.AhoraUtc)) return await ADtoAsync(db, envio, cancelacion);
            try
            {
                await db.SaveChangesAsync(cancelacion);
            }
            catch (DbUpdateConcurrencyException) when (intento < IntentosGuardar)
            {
                continue;
            }
            if (exportar) await exportador.ExportarAsync();
            return await ADtoAsync(db, envio, cancelacion);
        }
    }

    /// <summary>La cuenta conectada ahora y su nombre; "" y null si no hay ninguna (también si ha caducado).</summary>
    private (string Cuenta, string? Nombre) CuentaConectada() =>
        conexion.Estado() is { Estado: EstadoConexionCorreo.Conectado, Cuenta: { } cuenta } estado ? (cuenta, estado.Nombre) : ("", null);

    /// <summary>
    /// El primer destino válido de: los envíos a la misma empresa que salieron o quedaron sin confirmar (el último primero),
    /// los demás envíos a esa empresa en los que se escribió uno (también descartados, el último primero) y el
    /// <see cref="Preparacion.DestinoCorreo"/>. Si ninguno vale, vacío.
    /// </summary>
    private static async Task<string> DestinoPropuestoAsync(AppDbContext db, Candidatura candidatura, Preparacion preparacion,
        CancellationToken cancelacion)
    {
        var anteriores = await db.Envios.AsNoTracking()
            .Where(e => e.Destino != "" && e.Candidatura.EmpresaId == candidatura.EmpresaId)
            .Select(e => new { e.Id, e.Estado, e.Destino }).ToListAsync(cancelacion);
        var candidatos = anteriores
            .OrderByDescending(e => e.Estado is EstadoEnvio.Enviada or EstadoEnvio.SinConfirmar).ThenByDescending(e => e.Id)
            .Select(e => e.Destino).Append(preparacion.DestinoCorreo);
        foreach (var candidato in candidatos)
        {
            try
            {
                if (ValidacionCorreo.Destino(candidato, obligatoria: false) is { Length: > 0 } valido) return valido;
            }
            catch (ValidacionException)
            {
                // No vale (guardado con otras reglas, o la preparación): el siguiente.
            }
        }
        return "";
    }

    /// <summary>
    /// Guarda el borrador editado. Si otra petición lo ha cambiado entre medias (su estado o su resumen), no guarda nada:
    /// <see cref="CodigosEnvio.NoEditable"/> si ya no es un borrador y si no <see cref="CodigosEnvio.ResumenCambiado"/>. Si
    /// no ha cambiado nada, EF no manda el UPDATE (ni comprueba la concurrencia): entonces se relee para no responder con
    /// un borrador que ya no lo es.
    /// </summary>
    private static async Task GuardarEdicionAsync(AppDbContext db, Envio envio, CancellationToken cancelacion)
    {
        try
        {
            if (db.ChangeTracker.HasChanges())
            {
                await db.SaveChangesAsync(cancelacion);
                return;
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            // Lo de abajo dice qué ha pasado.
        }
        var actual = await db.Envios.AsNoTracking().FirstOrDefaultAsync(e => e.Id == envio.Id, cancelacion);
        if (actual is null || !actual.PuedeEditar) throw new ReglaNegocioException(Envio.MensajeNoEditable, CodigosEnvio.NoEditable);
        if (actual.HashResumen != envio.HashResumen) throw new ReglaNegocioException(MensajeResumenCambiado, CodigosEnvio.ResumenCambiado);
    }

    private static TipoAdjunto? Tipo(Documento? documento) => documento?.Tipo switch
    {
        TipoDocumento.CV => TipoAdjunto.Cv,
        TipoDocumento.Carta => TipoAdjunto.Carta,
        _ => null
    };

    /// <summary>
    /// Lo que el revisor de su preparación pide corregir a mano (<see cref="InformePreparacion.RevisarAMano"/>), uno por línea,
    /// con o sin «Ya lo he corregido» según quien pregunta (<see cref="IBotonCorregir"/>).
    /// </summary>
    private async Task<IEnumerable<string>> AvisosAManoAsync(AppDbContext db, Envio e, CancellationToken cancelacion)
    {
        var informe = await db.Preparaciones.AsNoTracking().Where(p => p.Id == e.PreparacionId && p.CandidaturaId == e.CandidaturaId)
            .Select(p => p.InformeRevisorJson).FirstOrDefaultAsync(cancelacion);
        return (InformePreparacion.Leer(informe)?.RevisarAMano ?? []).Select(a => TextoAvisoAMano(a, botonCorregir.Disponible));
    }

    /// <param name="avisoCarta">El de un borrador recién creado sin la carta (solo sale en esa respuesta).</param>
    private async Task<EnvioDto> ADtoAsync(AppDbContext db, Envio e, CancellationToken cancelacion, string? avisoCarta = null)
    {
        var avisos = new List<string>();
        if (avisoCarta is not null) avisos.Add(avisoCarta);
        var candidatura = await db.Candidaturas.AsNoTracking().Include(c => c.Empresa).FirstAsync(c => c.Id == e.CandidaturaId, cancelacion);
        var deLaEmpresa = await db.Candidaturas.AsNoTracking().Where(c => c.EmpresaId == candidatura.EmpresaId).ToListAsync(cancelacion);
        var ids = deLaEmpresa.Select(c => c.Id).ToList();
        var envios = await db.Envios.AsNoTracking().Where(x => ids.Contains(x.CandidaturaId)).ToListAsync(cancelacion);
        if (ReglasEnvio.AvisoMismaEmpresa(candidatura, deLaEmpresa, envios, reloj.AhoraUtc) is { } aviso) avisos.Add(aviso);
        if (opciones.SoloACuentaConectada && e.PuedeConfirmar) avisos.Add(AvisoSoloACuentaConectada);
        if (e.PuedeEditar) avisos.AddRange(await AvisosAManoAsync(db, e, cancelacion));

        var guardados = e.LeerAdjuntos();
        var idsAdjuntos = guardados.Select(a => a.DocumentoId).ToList();
        // Solo documentos de su candidatura: los adjuntos (por su tipo) y los de su preparación.
        var documentos = await db.Documentos.AsNoTracking()
            .Where(d => d.CandidaturaId == e.CandidaturaId && (d.PreparacionId == e.PreparacionId || idsAdjuntos.Contains(d.Id)))
            .ToListAsync(cancelacion);
        var adjuntos = guardados.Select(a => new AdjuntoEnvioDto(a.DocumentoId, a.Nombre, a.Bytes,
            Tipo(documentos.FirstOrDefault(d => d.Id == a.DocumentoId)))).ToList();
        // Si la preparación del envío fuera de otra candidatura, no se ofrece ninguno.
        var semana = await db.Preparaciones.AsNoTracking().Where(p => p.Id == e.PreparacionId && p.CandidaturaId == e.CandidaturaId)
            .Select(p => p.CarpetaSemana).FirstOrDefaultAsync(cancelacion);
        var disponibles = semana is null ? [] : LectorAdjuntos.Disponibles(e.CandidaturaId, e.PreparacionId, documentos)
            .Where(d => ResumenEnvio.EsNombrePdf(d.NombreArchivo))
            .Select(d => adjuntos.FirstOrDefault(a => a.DocumentoId == d.Id)
                         ?? new AdjuntoEnvioDto(d.Id, d.NombreArchivo, lector.Tamano(d, semana) ?? 0, Tipo(d)))
            .ToList();

        return new EnvioDto(e.Id, e.CandidaturaId, e.PreparacionId, e.Canal, e.Modo, e.Estado,
            e.Destino, e.Asunto, e.Cuerpo, adjuntos, disponibles, e.HashResumen, avisos, e.Error, e.CuentaRemitente.Length == 0 ? null : e.CuentaRemitente,
            e.FechaAlta, e.FechaEstado, e.ConfirmadoEn, e.FechaEnvio, e.TextoConfirmacion,
            e.PuedeEditar, e.PuedeConfirmar, e.PuedeCancelar, e.PuedeMarcarEnviada, e.PuedeDecirQueLaEnviaste);
    }
}
