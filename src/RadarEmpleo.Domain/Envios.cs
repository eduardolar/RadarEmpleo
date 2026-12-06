using System.Text.Json;

namespace RadarEmpleo.Domain;

/// <summary>Quién da el último paso de un envío. En la F9 siempre <see cref="Manual"/>: Eduardo pulsa «Enviar correo».</summary>
public enum ModoEnvio
{
    Manual,
    /// <summary>Hueco de la F11: la app envía sola lo que Eduardo haya dejado aprobado.</summary>
    Automatico
}

/// <summary>
/// Estado de un <see cref="Envio"/>. Están todos los del plan (se guardan como texto, así el índice de «uno que ocupa por
/// candidatura» no cambia en la F10), pero la F9 solo usa <see cref="EsperaTuOk"/>, <see cref="Enviando"/>,
/// <see cref="Enviada"/>, <see cref="SinConfirmar"/>, <see cref="Cancelada"/> y <see cref="Fallido"/>.
/// </summary>
public enum EstadoEnvio
{
    /// <summary>F10: el agente mira si la oferta sigue abierta y cómo se aplica.</summary>
    Comprobando,
    /// <summary>F10: el agente rellena el formulario del portal.</summary>
    Rellenando,
    /// <summary>Borrador listo: espera a que Eduardo lo revise y pulse «Enviar correo».</summary>
    EsperaTuOk,
    /// <summary>Se está mandando (en la F9, la petición a Graph).</summary>
    Enviando,
    Enviada,
    /// <summary>F10: el agente se ha parado y necesita a Eduardo (un captcha, un dato que falta…).</summary>
    NecesitaTuAyuda,
    /// <summary>
    /// F10: Eduardo solicita él mismo en el portal con la hoja de solicitud y dice «Ya la he enviado» (en la F10a, siempre;
    /// en la F10c, cuando el agente lo deja a medias).
    /// </summary>
    LoTerminasTu,
    /// <summary>No se sabe si salió (Graph no contestó, la app se cerró a medias): lo dice Eduardo.</summary>
    SinConfirmar,
    /// <summary>Borrador descartado por Eduardo antes de enviarlo.</summary>
    Cancelada,
    /// <summary>No salió (lo ha confirmado Eduardo tras quedar sin confirmar).</summary>
    Fallido,
    /// <summary>F10: la oferta ya no admite candidaturas.</summary>
    OfertaCerrada
}

/// <summary>
/// Los códigos fijos de los 409 de los envíos (la extensión <c>codigo</c> del ProblemDetails), como
/// <see cref="CodigosPreparacion"/>. Los de la conexión del correo (<c>CorreoSinConfigurar</c>, <c>CorreoNoConectado</c>)
/// son de <c>CodigosCorreo</c>, en Services.
/// </summary>
public static class CodigosEnvio
{
    /// <summary>Ya hay un envío abierto, enviado o sin confirmar para la candidatura: el 409 lleva además <c>envioActivoId</c>.</summary>
    public const string Activo = "EnvioActivo";
    /// <summary>La candidatura ya está en Enviada o más allá (Entrevista, Oferta).</summary>
    public const string YaEnviada = "YaEnviada";
    /// <summary>La candidatura no está en Preparada: al crear el borrador o, si ha cambiado con él abierto, al enviarlo.</summary>
    public const string CandidaturaNoPreparada = "CandidaturaNoPreparada";
    public const string SinPreparacionLista = "SinPreparacionLista";
    /// <summary>Hay una preparación trabajando (el mismo código de la F8, con <c>preparacionActivaId</c>).</summary>
    public const string PreparacionActiva = CodigosPreparacion.Activa;
    /// <summary>Ningún PDF vigente de la preparación, o no está en disco.</summary>
    public const string SinAdjuntos = "SinAdjuntos";
    /// <summary>El SHA-256 del PDF en disco no es el que dejó la revisión.</summary>
    public const string AdjuntoCambiado = "AdjuntoCambiado";
    public const string AdjuntosDemasiadoGrandes = "AdjuntosDemasiadoGrandes";
    /// <summary>El <c>hashResumen</c> mandado no es el actual: el front recarga la vista previa.</summary>
    public const string ResumenCambiado = "ResumenCambiado";
    /// <summary>Editar o descartar un envío que ya no es un borrador.</summary>
    public const string NoEditable = "EnvioNoEditable";
    /// <summary>Confirmar (o decir si salió) un envío que no está en el paso adecuado.</summary>
    public const string NoConfirmable = "EnvioNoConfirmable";
    /// <summary>En modo prueba (<c>Correo:SoloACuentaConectada</c>), un destino que no es la propia cuenta.</summary>
    public const string DestinoNoPermitido = "DestinoNoPermitido";
    /// <summary>La cuenta conectada al pulsar «Enviar correo» no es la que se vio en la vista previa (se reconectó otra).</summary>
    public const string CuentaCambiada = "CuentaCambiada";
    /// <summary>Pasar la candidatura a Enviada a mano con su correo a medias (borrador, enviándose o sin confirmar).</summary>
    public const string CorreoEnMarcha = "CorreoEnMarcha";
    /// <summary>
    /// Pasar la candidatura a Enviada a mano mientras el agente rellena el portal o espera a Eduardo (F10c). Uno que
    /// Eduardo termina él (<see cref="EstadoEnvio.LoTerminasTu"/>) no lo impide: se cierra como Enviada (D7 de la F10).
    /// </summary>
    public const string PortalEnMarcha = "PortalEnMarcha";
    /// <summary>Pedir la hoja de solicitud de un envío por correo: solo la tienen los de un portal.</summary>
    public const string NoEsPortal = "EnvioNoEsPortal";
    /// <summary>Pegar otras preguntas del formulario mientras Claude responde las anteriores de la misma solicitud (F10b).</summary>
    public const string PreguntasEnMarcha = "PreguntasEnMarcha";
}

/// <summary>
/// Un envío de una candidatura (F9: por correo, en modo Manual). El estado SOLO cambia con sus métodos:
/// <code>
/// (Nuevo) → EsperaTuOk ─EmpezarEnvio→ Enviando ─MarcarEnviada→ Enviada        (Outlook lo acepta)
///                                     Enviando ─Rechazar→ EsperaTuOk + Error     (no salió: se puede volver a pulsar)
///                                     Enviando ─DejarSinConfirmar→ SinConfirmar  (no se sabe, o la app se cerró)
/// EsperaTuOk ─Cancelar→ Cancelada
/// SinConfirmar ─ConfirmarQueSalio→ Enviada | ─ConfirmarQueNoSalio→ Fallido
/// </code>
/// Por un portal (F10a, LinkedIn, InfoJobs o la web de la empresa), Eduardo solicita él mismo en su navegador:
/// <code>
/// (NuevoPorPortal) → LoTerminasTu ─YaLaHeEnviado→ Enviada
///                    LoTerminasTu ─Cancelar→ Cancelada
/// </code>
/// Cualquier otra transición lanza <see cref="ReglaNegocioException"/> con su <see cref="CodigosEnvio"/> y no cambia nada.
/// El destino, el asunto y el cuerpo pasan por <see cref="ValidacionCorreo"/>, y <see cref="HashResumen"/> es siempre el
/// <see cref="ResumenEnvio.Hash"/> de lo guardado, con <see cref="CuentaRemitente"/>: solo sale desde la cuenta que se vio. Sin BD ni reloj: la hora llega de fuera, en UTC.
/// </summary>
public class Envio
{
    public const int LargoDestino = ValidacionCorreo.LargoDestino, LargoAsunto = ValidacionCorreo.LargoAsunto;
    public const int LargoCuerpo = ValidacionCorreo.LargoCuerpo, LargoHash = 64, LargoCuenta = 254;
    public const int LargoError = 1000, LargoTextoConfirmacion = 200;
    /// <summary>CV y carta.</summary>
    public const int MaximoAdjuntos = 2;

    public const string MensajeNoEditable = "Este correo ya no es un borrador: no se puede cambiar ni descartar.";
    public const string MensajeNoDescartablePortal = "Esta solicitud por el portal ya no está pendiente: no se puede descartar.";
    public const string MensajeNoPendientePortal = "Esta solicitud por el portal ya no está pendiente de que la envíes.";
    public const string MensajeEnlaceLargo = "El enlace de la oferta es demasiado largo.";
    public const string MensajeSinEnlace = "La candidatura no tiene el enlace de la oferta: añádelo en la ficha para solicitarla por el portal.";
    public const string MensajeEnlaceNoValido = "El enlace de la oferta no es una dirección web válida: corrígelo en la ficha.";
    public const string MensajeTextoConfirmacionLargo = "El texto de confirmación no puede pasar de 200 caracteres.";
    public const string MensajeTextoConfirmacionNoValido = "El texto de confirmación tiene caracteres de control o invisibles.";
    /// <summary>Campos de los 400 del envío por portal: el enlace es el de la candidatura; el texto, el que pega Eduardo.</summary>
    public const string CampoEnlace = "enlace", CampoTextoConfirmacion = "textoConfirmacion";
    public const string MensajeNoConfirmable = "Este correo ya no espera tu OK: se ha enviado, se está enviando o se ha descartado.";
    public const string MensajeNoEnviando = "Este correo no se está enviando.";
    public const string MensajeNoSinConfirmar = "Solo se puede decir si salió de un correo que está sin confirmar.";
    public const string MensajeSinAdjuntos = "No hay ningún PDF de la preparación que adjuntar.";
    public const string MensajeCuentaCambiada =
        "La cuenta de correo conectada ya no es la de la vista previa: revísala otra vez antes de enviar.";
    /// <summary>El motivo con el que queda sin confirmar el que se estaba enviando cuando se cerró la API.</summary>
    public const string MensajeInterrumpido = "La app se cerró mientras enviaba: mira en Enviados de Outlook si salió.";
    public const string MensajeNoSalio = "No salió (lo has confirmado tú).";
    public const string TextoAceptado = "Outlook aceptó el correo.";
    public const string TextoSalioSegunEduardo = "Has confirmado que salió.";
    /// <summary>El aviso de uno que salió pero no se pudo anotar en la ficha (la candidatura se ha quedado como estaba).</summary>
    public const string AvisoSinAnotarEnFicha =
        "El correo salió, pero no se pudo anotar en la ficha. Si la candidatura aún no está como Enviada, márcala a mano.";

    private static readonly JsonSerializerOptions OpcionesJson = new(JsonSerializerDefaults.Web);

    public int Id { get; set; }
    public int CandidaturaId { get; private set; }
    public Candidatura Candidatura { get; set; } = null!;
    /// <summary>La preparación Lista de la que salen los adjuntos.</summary>
    public int PreparacionId { get; private set; }
    public Preparacion Preparacion { get; set; } = null!;
    public CanalEnvio Canal { get; private set; }
    public ModoEnvio Modo { get; private set; }
    public EstadoEnvio Estado { get; private set; }
    /// <summary>
    /// Correo: una sola dirección, en minúsculas, vacía mientras Eduardo no la escribe (no se puede enviar así). Portal: el
    /// enlace de la oferta con https.
    /// </summary>
    public string Destino { get; private set; } = "";
    public string Asunto { get; private set; } = "";
    /// <summary>Texto plano, con los saltos como <c>\n</c>.</summary>
    public string Cuerpo { get; private set; } = "";
    /// <summary>Los <see cref="AdjuntoEnvio"/>, en JSON (<see cref="LeerAdjuntos"/>).</summary>
    public string AdjuntosJson { get; private set; } = "[]";
    /// <summary>
    /// El <see cref="ResumenEnvio.Hash"/> de la cuenta, el destino, el asunto, el cuerpo y los adjuntos guardados; por portal,
    /// el <see cref="ResumenEnvio.HashPortal"/> del canal, el enlace y los adjuntos.
    /// </summary>
    public string HashResumen { get; private set; } = "";
    /// <summary>
    /// La cuenta desde la que sale, en minúsculas: la conectada cuando se hizo o se editó la vista previa (la que vio
    /// Eduardo en «De»), y entra en el resumen. Vacía si entonces no había ninguna conectada (así no se puede enviar).
    /// </summary>
    public string CuentaRemitente { get; private set; } = "";
    public DateTime FechaAlta { get; private set; }
    /// <summary>Cuándo entró en su <see cref="Estado"/> actual.</summary>
    public DateTime FechaEstado { get; private set; }
    /// <summary>Cuándo pulsó Eduardo «Enviar correo» (el intento que está en marcha o el que salió).</summary>
    public DateTime? ConfirmadoEn { get; private set; }
    /// <summary>Cuándo salió: lo aceptó Outlook o, si quedó sin confirmar y Eduardo dice que salió, cuándo se intentó.</summary>
    public DateTime? FechaEnvio { get; private set; }
    public string? TextoConfirmacion { get; private set; }
    /// <summary>
    /// Por qué no salió o por qué no se sabe, en español para Eduardo. En uno Enviada, lo que falta por hacer a mano
    /// (<see cref="AvisoSinAnotarEnFicha"/>).
    /// </summary>
    public string? Error { get; private set; }

    /// <summary>
    /// Los estados que cuentan para «un solo envío por candidatura», por cualquier canal (el índice único filtrado de la BD):
    /// todos menos los que acaban sin enviar (Cancelada, Fallido, OfertaCerrada).
    /// </summary>
    public static readonly IReadOnlyList<EstadoEnvio> EstadosQueOcupan =
    [
        EstadoEnvio.Comprobando, EstadoEnvio.Rellenando, EstadoEnvio.EsperaTuOk, EstadoEnvio.Enviando, EstadoEnvio.Enviada,
        EstadoEnvio.NecesitaTuAyuda, EstadoEnvio.LoTerminasTu, EstadoEnvio.SinConfirmar
    ];

    /// <summary>Impide crear otro envío para la misma candidatura.</summary>
    public bool Ocupa => EstadosQueOcupan.Contains(Estado);

    /// <summary>
    /// Los que esperan a Eduardo («Esperan tu OK» en Inicio): el borrador por revisar, la solicitud por un portal que tiene
    /// que mandar él, el agente parado que necesita su ayuda y el que no se sabe si salió. Solo se resuelven desde el PC.
    /// </summary>
    public static readonly IReadOnlyList<EstadoEnvio> EstadosQueEsperanTuOk =
        [EstadoEnvio.EsperaTuOk, EstadoEnvio.NecesitaTuAyuda, EstadoEnvio.LoTerminasTu, EstadoEnvio.SinConfirmar];

    public bool PuedeEditar => Estado == EstadoEnvio.EsperaTuOk;
    public bool PuedeConfirmar => Estado == EstadoEnvio.EsperaTuOk;
    public bool PuedeCancelar => Estado is EstadoEnvio.EsperaTuOk or EstadoEnvio.LoTerminasTu;
    /// <summary>Por portal, pendiente de que Eduardo solicite: puede decir «Ya la he enviado».</summary>
    public bool PuedeDecirQueLaEnviaste => Estado == EstadoEnvio.LoTerminasTu;
    /// <summary>Sin confirmar: Eduardo puede decir «Sí, salió» o «No salió».</summary>
    public bool PuedeMarcarEnviada => Estado == EstadoEnvio.SinConfirmar;

    /// <summary>
    /// Un borrador de correo en EsperaTuOk desde <paramref name="ahoraUtc"/>, en modo Manual. El destino puede ir vacío.
    /// </summary>
    /// <param name="de">La cuenta conectada ahora (la pone el servidor, nunca el cliente), o null si no hay ninguna.</param>
    /// <exception cref="ValidacionException">El destino, el asunto o el cuerpo no son válidos (<see cref="ValidacionCorreo"/>).</exception>
    /// <exception cref="ReglaNegocioException">Sin adjuntos (<see cref="CodigosEnvio.SinAdjuntos"/>).</exception>
    /// <exception cref="ArgumentException">Más de <see cref="MaximoAdjuntos"/> o mal formados (los elige el servidor).</exception>
    public static Envio Nuevo(int candidaturaId, int preparacionId, string? de, string? para, string? asunto, string? cuerpo,
        IReadOnlyCollection<AdjuntoEnvio> adjuntos, DateTime ahoraUtc)
    {
        var envio = new Envio
        {
            CandidaturaId = candidaturaId,
            PreparacionId = preparacionId,
            Canal = CanalEnvio.Correo,
            Modo = ModoEnvio.Manual,
            Estado = EstadoEnvio.EsperaTuOk,
            FechaAlta = ahoraUtc,
            FechaEstado = ahoraUtc
        };
        envio.Guardar(de, para, asunto, cuerpo, adjuntos);
        return envio;
    }

    /// <summary>
    /// Un envío por portal en LoTerminasTu desde <paramref name="ahoraUtc"/>, en modo Manual: Eduardo solicita en su
    /// navegador con la hoja de solicitud y dice «Ya la he enviado». Sin asunto, cuerpo ni cuenta.
    /// </summary>
    /// <param name="enlace">El de la candidatura: se guarda en <see cref="Destino"/> con https (<see cref="Enlaces.ConHttps"/>).</param>
    /// <exception cref="ArgumentException">El canal es el correo (va por <see cref="Nuevo"/>) o no existe, o los adjuntos
    /// son más de <see cref="MaximoAdjuntos"/> o están mal formados (los elige el servidor).</exception>
    /// <exception cref="ValidacionException">El enlace falta, no es una dirección web, lleva usuario o contraseña, o pasa
    /// de <see cref="LargoDestino"/> (campo <c>enlace</c>).</exception>
    /// <exception cref="ReglaNegocioException">Sin adjuntos (<see cref="CodigosEnvio.SinAdjuntos"/>).</exception>
    public static Envio NuevoPorPortal(int candidaturaId, int preparacionId, CanalEnvio canal, string? enlace,
        IReadOnlyCollection<AdjuntoEnvio> adjuntos, DateTime ahoraUtc)
    {
        if (canal == CanalEnvio.Correo || !Enum.IsDefined(canal))
            throw new ArgumentException("Un envío por portal es por LinkedIn, InfoJobs o la web de la empresa.", nameof(canal));
        var destino = EnlacePortal(enlace);
        ComprobarAdjuntos(adjuntos);
        return new Envio
        {
            CandidaturaId = candidaturaId,
            PreparacionId = preparacionId,
            Canal = canal,
            Modo = ModoEnvio.Manual,
            Estado = EstadoEnvio.LoTerminasTu,
            Destino = destino,
            AdjuntosJson = SerializarAdjuntos(adjuntos),
            HashResumen = ResumenEnvio.HashPortal(canal, destino, adjuntos),
            FechaAlta = ahoraUtc,
            FechaEstado = ahoraUtc
        };
    }

    /// <summary>
    /// Cambia la cuenta, el destino, el asunto, el cuerpo y los adjuntos del borrador, y con ellos el <see cref="HashResumen"/>.
    /// Borra el <see cref="Error"/> de un intento anterior: lo que se ve ya es otra cosa.
    /// </summary>
    /// <param name="de">La cuenta conectada ahora (la pone el servidor), o null si no hay ninguna.</param>
    /// <exception cref="ReglaNegocioException">No está en EsperaTuOk (<see cref="CodigosEnvio.NoEditable"/>) o sin adjuntos.</exception>
    /// <exception cref="ValidacionException">Algún campo no es válido: no cambia nada.</exception>
    public void EditarCorreo(string? de, string? para, string? asunto, string? cuerpo, IReadOnlyCollection<AdjuntoEnvio> adjuntos)
    {
        if (!PuedeEditar) throw new ReglaNegocioException(MensajeNoEditable, CodigosEnvio.NoEditable);
        Guardar(de, para, asunto, cuerpo, adjuntos);
        Error = null;
    }

    /// <summary>
    /// Cambia solo los adjuntos del borrador (un PDF corregido a mano tiene otro hash), y con ellos el <see cref="HashResumen"/>.
    /// A diferencia de <see cref="EditarCorreo"/>, conserva el <see cref="Error"/> de un intento anterior.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No está en EsperaTuOk (<see cref="CodigosEnvio.NoEditable"/>) o sin adjuntos.</exception>
    public void CambiarAdjuntos(IReadOnlyCollection<AdjuntoEnvio> adjuntos)
    {
        if (!PuedeEditar) throw new ReglaNegocioException(MensajeNoEditable, CodigosEnvio.NoEditable);
        Guardar(CuentaRemitente, Destino, Asunto, Cuerpo, adjuntos);
    }

    /// <summary>Los adjuntos guardados.</summary>
    public IReadOnlyList<AdjuntoEnvio> LeerAdjuntos() => LeerAdjuntos(AdjuntosJson);

    /// <summary>Los adjuntos de un <see cref="AdjuntosJson"/> leído sin cargar el envío entero (en una proyección).</summary>
    public static IReadOnlyList<AdjuntoEnvio> LeerAdjuntos(string adjuntosJson) =>
        JsonSerializer.Deserialize<List<AdjuntoEnvio>>(adjuntosJson, OpcionesJson) ?? [];

    /// <summary>
    /// El resumen de lo guardado con <paramref name="adjuntos"/> releídos del disco: si no es <see cref="HashResumen"/>, algo
    /// ha cambiado desde la vista previa.
    /// </summary>
    public string CalcularResumen(IEnumerable<AdjuntoEnvio> adjuntos) => Canal == CanalEnvio.Correo
        ? ResumenEnvio.Hash(CuentaRemitente, Destino, Asunto, Cuerpo, adjuntos)
        : ResumenEnvio.HashPortal(Canal, Destino, adjuntos);

    /// <summary>
    /// Es un «Enviar correo» repetido (doble clic, reintento del navegador): ya se está enviando, ya salió o quedó sin
    /// confirmar con este mismo resumen. Se responde con el estado actual sin mandar nada.
    /// </summary>
    public bool EsConfirmacionRepetida(string? hashResumen) =>
        Estado is EstadoEnvio.Enviando or EstadoEnvio.Enviada or EstadoEnvio.SinConfirmar
        && string.Equals(HashResumen, hashResumen, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// EsperaTuOk → Enviando: Eduardo ha pulsado «Enviar correo» y <paramref name="cuentaConectada"/> (la del token con el
    /// que se va a mandar) es la <see cref="CuentaRemitente"/> que vio en la vista previa.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No está en EsperaTuOk (<see cref="CodigosEnvio.NoConfirmable"/>), o la cuenta
    /// conectada es otra o la vista previa se hizo sin ninguna (<see cref="CodigosEnvio.CuentaCambiada"/>).</exception>
    /// <exception cref="ValidacionException">Sin destino (campo <c>para</c>).</exception>
    public void EmpezarEnvio(string cuentaConectada, DateTime ahoraUtc)
    {
        if (!PuedeConfirmar) throw new ReglaNegocioException(MensajeNoConfirmable, CodigosEnvio.NoConfirmable);
        ValidacionCorreo.Destino(Destino, obligatoria: true);
        ArgumentException.ThrowIfNullOrWhiteSpace(cuentaConectada);
        if (CuentaRemitente.Length == 0 || NormalizarCuenta(cuentaConectada) != CuentaRemitente)
            throw new ReglaNegocioException(MensajeCuentaCambiada, CodigosEnvio.CuentaCambiada);
        ConfirmadoEn = ahoraUtc;
        Error = null;
        Pasar(EstadoEnvio.Enviando, ahoraUtc);
    }

    /// <summary>Enviando → Enviada: Outlook lo ha aceptado.</summary>
    /// <param name="aviso">Lo que queda por hacer a mano (<see cref="AvisoSinAnotarEnFicha"/>), en <see cref="Error"/>.</param>
    public void MarcarEnviada(DateTime ahoraUtc, string? aviso = null)
    {
        ExigirEnviando();
        FechaEnvio = ahoraUtc;
        TextoConfirmacion = TextoAceptado;
        Error = aviso;
        Pasar(EstadoEnvio.Enviada, ahoraUtc);
    }

    /// <summary>Enviando → EsperaTuOk con el <paramref name="error"/>: seguro que no salió; se puede volver a pulsar.</summary>
    public void Rechazar(string error, DateTime ahoraUtc)
    {
        ExigirEnviando();
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Error = Textos.Recortar(error, LargoError);
        ConfirmadoEn = null;
        Pasar(EstadoEnvio.EsperaTuOk, ahoraUtc);
    }

    /// <summary>Enviando → SinConfirmar con el <paramref name="motivo"/>: no se sabe si salió. Nunca se reintenta solo.</summary>
    public void DejarSinConfirmar(string motivo, DateTime ahoraUtc)
    {
        ExigirEnviando();
        ArgumentException.ThrowIfNullOrWhiteSpace(motivo);
        Error = Textos.Recortar(motivo, LargoError);
        Pasar(EstadoEnvio.SinConfirmar, ahoraUtc);
    }

    /// <summary>EsperaTuOk o LoTerminasTu → Cancelada: Eduardo descarta el borrador o la solicitud por el portal.</summary>
    /// <exception cref="ReglaNegocioException">En otro estado (<see cref="CodigosEnvio.NoEditable"/>).</exception>
    public void Cancelar(DateTime ahoraUtc)
    {
        if (!PuedeCancelar)
            throw new ReglaNegocioException(Canal == CanalEnvio.Correo ? MensajeNoEditable : MensajeNoDescartablePortal,
                CodigosEnvio.NoEditable);
        Pasar(EstadoEnvio.Cancelada, ahoraUtc);
    }

    /// <summary>
    /// LoTerminasTu → Enviada: Eduardo ha solicitado él mismo en el portal. <see cref="TextoConfirmacion"/> es lo que haya
    /// pegado del portal (con los saltos y espacios seguidos como un espacio) o, si no pega nada, «La enviaste tú por …».
    /// </summary>
    /// <exception cref="ReglaNegocioException">No está en LoTerminasTu (<see cref="CodigosEnvio.NoConfirmable"/>).</exception>
    /// <exception cref="ValidacionException">El texto pasa de <see cref="LargoTextoConfirmacion"/> o tiene controles,
    /// invisibles o marcas de dirección del texto (campo <c>textoConfirmacion</c>): no cambia nada.</exception>
    public void YaLaHeEnviado(string? textoConfirmacion, DateTime ahoraUtc)
    {
        if (!PuedeDecirQueLaEnviaste) throw new ReglaNegocioException(MensajeNoPendientePortal, CodigosEnvio.NoConfirmable);
        var texto = string.Join(' ', (textoConfirmacion ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (texto.Length > LargoTextoConfirmacion)
            throw new ValidacionException(MensajeTextoConfirmacionLargo, CampoTextoConfirmacion);
        if (Textos.PrimerInvisibleSalvoEmoji(texto) is not null)
            throw new ValidacionException(MensajeTextoConfirmacionNoValido, CampoTextoConfirmacion);

        ConfirmadoEn = ahoraUtc;
        FechaEnvio = ahoraUtc;
        TextoConfirmacion = texto.Length > 0 ? texto : $"La enviaste tú por {NombrePortal(Canal)}.";
        Error = null;
        Pasar(EstadoEnvio.Enviada, ahoraUtc);
    }

    /// <summary>Cómo se nombra el canal en una frase: «LinkedIn», «InfoJobs», «la web de la empresa» o «correo».</summary>
    public static string NombrePortal(CanalEnvio canal) => canal switch
    {
        CanalEnvio.LinkedIn => "LinkedIn",
        CanalEnvio.InfoJobs => "InfoJobs",
        CanalEnvio.WebEmpresa => "la web de la empresa",
        _ => "correo"
    };

    /// <summary>SinConfirmar → Enviada: Eduardo lo ha visto en Enviados. Salió cuando se intentó (<see cref="ConfirmadoEn"/>).</summary>
    /// <param name="texto">Quién lo sabe: Eduardo (<see cref="TextoSalioSegunEduardo"/>) u Outlook, si su respuesta llega
    /// después de que otra API lo diera por cortado (<see cref="TextoAceptado"/>).</param>
    /// <exception cref="ReglaNegocioException">No está en SinConfirmar (<see cref="CodigosEnvio.NoConfirmable"/>).</exception>
    public void ConfirmarQueSalio(DateTime ahoraUtc, string texto = TextoSalioSegunEduardo)
    {
        ExigirSinConfirmar();
        ArgumentException.ThrowIfNullOrWhiteSpace(texto);
        FechaEnvio = ConfirmadoEn ?? ahoraUtc;
        TextoConfirmacion = texto;
        Error = null;
        Pasar(EstadoEnvio.Enviada, ahoraUtc);
    }

    /// <summary>SinConfirmar → Fallido: Eduardo dice que no salió. Deja de ocupar: se puede preparar otro envío.</summary>
    /// <exception cref="ReglaNegocioException">No está en SinConfirmar (<see cref="CodigosEnvio.NoConfirmable"/>).</exception>
    public void ConfirmarQueNoSalio(DateTime ahoraUtc)
    {
        ExigirSinConfirmar();
        Error = MensajeNoSalio;
        Pasar(EstadoEnvio.Fallido, ahoraUtc);
    }

    /// <summary>Valida todo antes de tocar nada, y guarda con el resumen nuevo.</summary>
    private void Guardar(string? de, string? para, string? asunto, string? cuerpo, IReadOnlyCollection<AdjuntoEnvio> adjuntos)
    {
        var cuenta = NormalizarCuenta(de);
        var destino = ValidacionCorreo.Destino(para, obligatoria: false);
        var asuntoValido = ValidacionCorreo.Asunto(asunto);
        var cuerpoValido = ValidacionCorreo.Cuerpo(cuerpo);
        ComprobarAdjuntos(adjuntos);
        var hash = ResumenEnvio.Hash(cuenta, destino, asuntoValido, cuerpoValido, adjuntos);

        CuentaRemitente = cuenta;
        Destino = destino;
        Asunto = asuntoValido;
        Cuerpo = cuerpoValido;
        AdjuntosJson = SerializarAdjuntos(adjuntos);
        HashResumen = hash;
    }

    /// <exception cref="ReglaNegocioException">Ninguno (<see cref="CodigosEnvio.SinAdjuntos"/>).</exception>
    /// <exception cref="ArgumentException">Más de <see cref="MaximoAdjuntos"/>.</exception>
    private static void ComprobarAdjuntos(IReadOnlyCollection<AdjuntoEnvio> adjuntos)
    {
        ArgumentNullException.ThrowIfNull(adjuntos);
        if (adjuntos.Count == 0) throw new ReglaNegocioException(MensajeSinAdjuntos, CodigosEnvio.SinAdjuntos);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(adjuntos.Count, MaximoAdjuntos, nameof(adjuntos));
    }

    private static string SerializarAdjuntos(IEnumerable<AdjuntoEnvio> adjuntos) =>
        JsonSerializer.Serialize(adjuntos.OrderBy(a => a.DocumentoId)
            .Select(a => a with { Sha256 = a.Sha256.ToLowerInvariant() }), OpcionesJson);

    /// <summary>
    /// El enlace de la oferta con https, sin espacios alrededor: el que se abre para solicitar. Si pasa de
    /// <see cref="LargoDestino"/> y es una oferta de LinkedIn, se guarda corto: <c>https://www.linkedin.com/jobs/view/{id}</c>.
    /// </summary>
    /// <exception cref="ValidacionException">Falta, no es una dirección web, lleva usuario o contraseña, tiene controles o
    /// invisibles, o pasa de <see cref="LargoDestino"/>.</exception>
    private static string EnlacePortal(string? enlace)
    {
        var conHttps = Enlaces.ConHttps(enlace);
        if (conHttps is "") throw new ValidacionException(MensajeSinEnlace, CampoEnlace);
        if (conHttps is null || conHttps.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) || Textos.PrimerInvisible(conHttps) is not null
            || !Uri.TryCreate(conHttps, UriKind.Absolute, out var url) || url.UserInfo.Length > 0)
            throw new ValidacionException(MensajeEnlaceNoValido, CampoEnlace);
        // Una oferta de LinkedIn con muchos parámetros de seguimiento: basta su id.
        if (conHttps.Length > LargoDestino && LinkedIn.IdOferta(conHttps) is { } id)
            conHttps = $"https://{LinkedIn.HostInvitado}/jobs/view/{id}";
        if (conHttps.Length > LargoDestino) throw new ValidacionException(MensajeEnlaceLargo, CampoEnlace);
        return conHttps;
    }

    /// <summary>La cuenta sin espacios alrededor y en minúsculas ("" si no hay).</summary>
    /// <exception cref="ArgumentException">Más larga de <see cref="LargoCuenta"/> o con controles o invisibles (la da el
    /// servidor: es un fallo de código o de la conexión).</exception>
    private static string NormalizarCuenta(string? cuenta)
    {
        var normalizada = (cuenta ?? "").Trim().ToLowerInvariant();
        if (normalizada.Length > LargoCuenta || normalizada.Any(char.IsControl) || Textos.PrimerInvisible(normalizada) is not null)
            throw new ArgumentException("La cuenta de correo no es válida.", nameof(cuenta));
        return normalizada;
    }

    private void Pasar(EstadoEnvio estado, DateTime ahoraUtc)
    {
        Estado = estado;
        FechaEstado = ahoraUtc;
    }

    private void ExigirEnviando()
    {
        if (Estado != EstadoEnvio.Enviando) throw new ReglaNegocioException(MensajeNoEnviando, CodigosEnvio.NoConfirmable);
    }

    private void ExigirSinConfirmar()
    {
        if (!PuedeMarcarEnviada) throw new ReglaNegocioException(MensajeNoSinConfirmar, CodigosEnvio.NoConfirmable);
    }
}
