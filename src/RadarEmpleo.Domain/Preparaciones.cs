namespace RadarEmpleo.Domain;

/// <summary>
/// Estado de una <see cref="Preparacion"/>. Los cuatro primeros son los de trabajo («activa»): hay un paso en cola o en
/// marcha. <see cref="Lista"/>, <see cref="ConFallos"/>, <see cref="Error"/> y <see cref="Cancelada"/> son de reposo.
/// </summary>
public enum EstadoPreparacion
{
    /// <summary>Creada; todavía no ha empezado a redactar.</summary>
    EnCola,
    /// <summary>Claude propone los textos del CV (y de la carta) y la app escribe los documentos.</summary>
    Redactando,
    /// <summary>El revisor comprueba los documentos.</summary>
    Revisando,
    /// <summary>Claude arregla los fallos de la revisión (o de las reglas de la app).</summary>
    Corrigiendo,
    /// <summary>Revisada sin fallos, o aceptada por Eduardo con ellos (<see cref="Preparacion.AceptadaPorEduardo"/>).</summary>
    Lista,
    /// <summary>Se han gastado las correcciones y siguen quedando fallos: decide Eduardo.</summary>
    ConFallos,
    /// <summary>Un paso ha fallado (tiempo, tope de gasto, Word…). Se puede reintentar.</summary>
    Error,
    /// <summary>Cancelada por Eduardo.</summary>
    Cancelada
}

/// <summary>Lo que dice la última revisión de los documentos.</summary>
public enum VeredictoRevision
{
    /// <summary>Sin fallos: se puede enviar.</summary>
    Lista,
    /// <summary>Hay fallos que arreglar.</summary>
    Corregir
}

/// <summary>Por dónde se piensa enviar la candidatura (se usará en la F9-F10).</summary>
public enum CanalEnvio
{
    Correo,
    LinkedIn,
    InfoJobs,
    WebEmpresa
}

/// <summary>
/// Los códigos fijos de los 409 de las preparaciones (la extensión <c>codigo</c> del ProblemDetails): el front decide con
/// ellos qué hacer sin leer el texto, que va en <c>detail</c>. Los lanzan el dominio, la cola y el servicio de la API.
/// </summary>
public static class CodigosPreparacion
{
    /// <summary>Ya hay una en marcha para la candidatura: el 409 lleva además <c>preparacionActivaId</c>.</summary>
    public const string Activa = "PreparacionActiva";
    public const string CandidaturaNoDetectada = "CandidaturaNoDetectada";
    public const string OfertaCerrada = "OfertaCerrada";
    public const string SinAnalisisEncaje = "SinAnalisisEncaje";
    public const string SinCarpetaCurriculum = "SinCarpetaCurriculum";
    public const string SinNombreArchivos = "SinNombreArchivos";
    public const string SinCvPartida = "SinCvPartida";
    /// <summary>No se pueden leer los CV de Curriculum (un archivo o una carpeta bloqueados…).</summary>
    public const string CvsIlegibles = "CvsIlegibles";
    /// <summary>Todos los sufijos («_2» … «_99») están ocupados en la carpeta de la semana.</summary>
    public const string SinNombreLibre = "SinNombreLibre";
    /// <summary>Cancelar (u otra cosa de trabajo) en una que ya ha terminado.</summary>
    public const string NoActiva = "PreparacionNoActiva";
    /// <summary>Reintentar una que no está en Error ni en ConFallos.</summary>
    public const string NoReintentable = "PreparacionNoReintentable";
    /// <summary>Ha cambiado entre medias (otra pestaña, el paso que termina): se vuelve a pedir.</summary>
    public const string Cambiada = "PreparacionCambiada";
    /// <summary>El paso no cabe en el tope de uso de la preparación (reintentar no se lo salta).</summary>
    public const string TopePreparacion = "TopePreparacion";
    public const string TopeDiario = "TopeDiario";
    /// <summary>Los agentes no pueden ponerse con ella ahora (otra ventana lleva la cola, todavía arrancando…).</summary>
    public const string AgentesNoDisponibles = "AgentesNoDisponibles";
    /// <summary>«Usarla igualmente» en una que no ha quedado con fallos.</summary>
    public const string NoUsableIgualmente = "PreparacionNoUsableIgualmente";
    /// <summary>«Usarla igualmente» con fallos de las reglas de la app: la última vuelta no dejó documentos que publicar.</summary>
    public const string FallosDeReglas = "FallosDeReglas";
    /// <summary>No se han podido dejar los documentos en la carpeta de la semana (el <c>detail</c> dice por qué).</summary>
    public const string NoPublicada = "PreparacionNoPublicada";
    /// <summary>«Ya lo he corregido» no se puede: falta el Word, no ocupa una página, no se puede pasar a PDF… (el <c>detail</c> dice por qué).</summary>
    public const string NoCorregible = "DocumentoNoCorregible";
    /// <summary>«Volver a revisar» una que no está Lista ni con fallos del revisor, que no es la última de su candidatura,
    /// que se ha corregido a mano («Ya lo he corregido») o cuya candidatura ya no está en Detectada ni en Preparada.</summary>
    public const string NoRevisable = "PreparacionNoRevisable";
    /// <summary>«Volver a revisar» con un correo preparado, en curso o enviado: el 409 lleva además <c>envioActivoId</c>.</summary>
    public const string EnvioActivo = CodigosEnvio.Activo;
    /// <summary>«Volver a revisar» sin los documentos de su vuelta en la carpeta de la preparación (borrada o incompleta).</summary>
    public const string SinDocumentos = "SinDocumentos";
}

/// <summary>
/// Una preparación de CV y carta para una candidatura (F8). El estado SOLO cambia con sus métodos, que siguen esta máquina:
/// <code>
/// EnCola → Redactando → Revisando → (Corrigiendo → Revisando)×2 → Lista | ConFallos
/// Redactando | Corrigiendo → Corrigiendo | ConFallos   (las reglas de la app fallan: no llega al revisor)
/// EnCola | Redactando | Revisando | Corrigiendo → Error | Cancelada
/// Revisando → Error (FallarAlPublicar: el revisor la aprueba, pero sus documentos no se pueden dejar en la semana)
/// ConFallos → Lista (UsarIgualmente, solo si los fallos son del revisor) | Corrigiendo (Reintentar, con una corrección más)
/// Error → el estado en el que falló (Reintentar) | Lista (ReintentarPublicacion, si falló al publicar)
/// Lista | ConFallos (del revisor) → Revisando (VolverARevisar, «revisión otra vez») → Lista (Aprobar) | ConFallos (AnotarFallos,
///   sin corregir sola) | el estado de antes (Fallar o Cancelar: con <see cref="Preparacion.AvisoRevision"/>, sin pasar por Error)
/// </code>
/// Cualquier otra transición lanza <see cref="ReglaNegocioException"/> con su <see cref="CodigosPreparacion"/>. Sin BD ni reloj: la hora llega de fuera, en UTC.
/// </summary>
public class Preparacion
{
    public const int LargoRuta = Documento.LargoRutaRelativa, LargoStack = 20, LargoCarpetaSemana = 100;
    public const int LargoDestinoCorreo = 254, LargoError = 1000;

    /// <summary>Correcciones que se hacen solas antes de dejarla en <see cref="EstadoPreparacion.ConFallos"/>.</summary>
    public const int CorreccionesAutomaticas = 2;

    /// <summary>Error que queda en la que estaba trabajando cuando se cerró la API.</summary>
    public const string MensajeInterrumpida = "Se cortó porque la app se cerró mientras trabajaba.";

    public const string MensajeTerminada = "Esta preparación ya ha terminado.";
    public const string MensajeOtroPaso = "Esta preparación no está en el paso adecuado para eso.";
    public const string MensajeNoReintentable = "Solo se puede reintentar una preparación que ha fallado o ha quedado con fallos.";
    public const string MensajeNoUsableIgualmente = "Solo se puede usar igualmente una preparación que ha quedado con fallos.";
    public const string MensajeFallosDeReglas = "La última corrección no dejó un CV válido: pulsa «Corregir otra vez».";
    public const string MensajeNoRevisable =
        "Solo se puede volver a revisar una preparación lista o que ha quedado con fallos del revisor.";
    /// <summary>El <see cref="AvisoRevision"/> de una revisión otra vez cancelada.</summary>
    public const string MensajeRevisionCancelada = "Se canceló la revisión: la preparación sigue como estaba.";

    public int Id { get; set; }
    public int CandidaturaId { get; set; }
    public Candidatura Candidatura { get; set; } = null!;
    public EstadoPreparacion Estado { get; private set; }
    /// <summary>
    /// Número del paso actual, desde 1 (0 mientras está en cola). Sube cada vez que empieza un paso de trabajo (redactar,
    /// revisar, corregir o repetir uno que falló) y es el <see cref="EjecucionAgente.Paso"/> de la ejecución que lo hace:
    /// el resultado de una ejecución con otro número es de un paso viejo y no se aplica.
    /// </summary>
    public int Paso { get; private set; }
    /// <summary>
    /// Correcciones empezadas: 0 en la primera redacción, 1 y 2 en las correcciones. Nunca baja (da nombre a la carpeta
    /// <c>vuelta-n</c>) y no pasa de <see cref="VueltasMaximas"/>.
    /// </summary>
    public int Vuelta { get; private set; }
    /// <summary>Correcciones de más que ha pedido Eduardo desde ConFallos («Corregir otra vez»).</summary>
    public int CorreccionesExtra { get; private set; }
    /// <summary>CV del que se parte, como ruta dentro de Curriculum, con «/».</summary>
    public string CvPartidaRuta { get; set; } = "";
    /// <summary>El <c>&lt;Stack&gt;</c> del nombre del CV («NET», «Angular»…).</summary>
    public string Stack { get; set; } = "";
    public bool ConCarta { get; set; }
    public CanalEnvio? CanalPrevisto { get; set; }
    public string? DestinoCorreo { get; set; }
    /// <summary>Nombre de la carpeta de la semana en la que se dejan los documentos (<see cref="CarpetasSemana.Nombre(DateTime)"/>).</summary>
    public string CarpetaSemana { get; set; } = "";
    /// <summary>El de la última revisión; null si todavía no se ha revisado. Si las reglas de la app fallan, es Corregir.</summary>
    public VeredictoRevision? Veredicto { get; private set; }
    /// <summary>La última revisión (fallos y sugerencias), en JSON.</summary>
    public string? InformeRevisorJson { get; private set; }
    /// <summary>
    /// Los últimos fallos son de las reglas de la app (2 páginas, un tramo fijo cambiado…) y no del revisor: los documentos
    /// de la última vuelta no valen y no se pueden publicar, así que no cabe «Usarla igualmente».
    /// </summary>
    public bool FallosDeReglas { get; private set; }
    /// <summary>Lo que ha cambiado respecto al CV de partida, en JSON (lista de frases).</summary>
    public string? CambiosJson { get; private set; }
    /// <summary>Qué decir en la entrevista de lo que no se tiene, en JSON (lista de frases).</summary>
    public string? PuentesJson { get; private set; }
    /// <summary>Dudas para Eduardo, en JSON (lista de frases).</summary>
    public string? DudasJson { get; private set; }
    /// <summary>Eduardo la ha dado por buena con fallos («Usarla igualmente»).</summary>
    public bool AceptadaPorEduardo { get; private set; }
    /// <summary>Lo gastado en todos sus pasos.</summary>
    public decimal CosteUsd { get; private set; }
    /// <summary>Cuándo se pidió.</summary>
    public DateTime FechaAlta { get; set; }
    /// <summary>Cuándo empezó a redactar por primera vez.</summary>
    public DateTime? Inicio { get; private set; }
    /// <summary>Cuándo entró en su <see cref="Estado"/> actual.</summary>
    public DateTime FechaEstado { get; private set; }
    /// <summary>Cuándo quedó en reposo (Lista, ConFallos, Error o Cancelada); null mientras trabaja.</summary>
    public DateTime? Fin { get; private set; }
    /// <summary>Mensaje en español para Eduardo (el detalle técnico va al log).</summary>
    public string? Error { get; private set; }
    /// <summary>En qué estado estaba cuando falló: a él vuelve <see cref="Reintentar"/>.</summary>
    public EstadoPreparacion? EstadoAlFallar { get; private set; }
    /// <summary>
    /// Mientras revisa otra vez (<see cref="VolverARevisar"/>): el estado al que vuelve si la revisión falla o se cancela
    /// (Lista o ConFallos). Null en cualquier otro paso: es lo que distingue una «revisión otra vez» de la normal.
    /// </summary>
    public EstadoPreparacion? EstadoAntesDeRevisar { get; private set; }
    /// <summary>
    /// Por qué no salió la última revisión otra vez (falló o se canceló); se borra al empezar otro paso, al quedársela así
    /// (<see cref="UsarIgualmente"/>) y al dar un documento por corregido (<see cref="CambiarInformeLista"/>).
    /// </summary>
    public string? AvisoRevision { get; private set; }

    /// <summary>Los documentos que ha publicado en la ficha.</summary>
    public ICollection<Documento> Documentos { get; set; } = new List<Documento>();

    /// <summary>Tiene un paso en cola o en marcha. Solo puede haber una activa por candidatura.</summary>
    public bool EsActiva => EstadosActivos.Contains(Estado);

    /// <summary>Los estados de trabajo: los que cuentan para «una sola preparación activa por candidatura».</summary>
    public static readonly IReadOnlyList<EstadoPreparacion> EstadosActivos =
        [EstadoPreparacion.EnCola, EstadoPreparacion.Redactando, EstadoPreparacion.Revisando, EstadoPreparacion.Corrigiendo];

    /// <summary>Correcciones que puede llegar a hacer: las automáticas más las que ha pedido Eduardo.</summary>
    public int VueltasMaximas => CorreccionesAutomaticas + CorreccionesExtra;

    /// <summary>Si todavía puede corregir sola otra vez.</summary>
    public bool QuedanCorrecciones => Vuelta < VueltasMaximas;

    public bool PuedeCancelar => EsActiva;
    public bool PuedeReintentar => Estado is EstadoPreparacion.Error or EstadoPreparacion.ConFallos;
    /// <summary>Con fallos del revisor sobre documentos que cumplen las reglas de la app: hay algo que publicar.</summary>
    public bool PuedeUsarIgualmente => Estado == EstadoPreparacion.ConFallos && !FallosDeReglas;
    /// <summary>Lista, o con fallos del revisor: sus documentos de la última vuelta valen y se pueden revisar otra vez.</summary>
    public bool PuedeVolverARevisar => Estado == EstadoPreparacion.Lista || PuedeUsarIgualmente;
    /// <summary>Está revisando otra vez (<see cref="VolverARevisar"/>), no como paso tras redactar o corregir.</summary>
    public bool RevisandoOtraVez => EstadoAntesDeRevisar is not null;
    /// <summary>
    /// La última revisión otra vez no falló: la canceló Eduardo (<see cref="AvisoRevision"/> es
    /// <see cref="MensajeRevisionCancelada"/>). No hay nada que avisar, solo que sigue como estaba.
    /// </summary>
    public bool RevisionCancelada => AvisoRevision == MensajeRevisionCancelada;

    /// <summary>
    /// La ejecución que tiene que estar en cola o en marcha mientras está activa: Redactar en EnCola (será el paso 1, que
    /// empieza con <see cref="EmpezarRedaccion"/> cuando la cola la lanza), en Redactando y en Corrigiendo (la corrección es
    /// otra redacción, con los fallos); Revisar en Revisando. Null en reposo: no hay nada que lanzar.
    /// </summary>
    public (TareaAgente Tarea, int Paso)? EjecucionPendiente => Estado switch
    {
        EstadoPreparacion.EnCola => (TareaAgente.Redactar, Paso + 1),
        EstadoPreparacion.Redactando or EstadoPreparacion.Corrigiendo => (TareaAgente.Redactar, Paso),
        EstadoPreparacion.Revisando => (TareaAgente.Revisar, Paso),
        _ => null
    };

    /// <summary>Una preparación nueva, en cola desde <paramref name="ahoraUtc"/>.</summary>
    /// <exception cref="ArgumentException">Falta la ruta, el stack o la carpeta (los valida antes el servicio: aquí son de código).</exception>
    public static Preparacion Nueva(int candidaturaId, string cvPartidaRuta, string stack, bool conCarta, string carpetaSemana,
        DateTime ahoraUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cvPartidaRuta);
        ArgumentException.ThrowIfNullOrWhiteSpace(stack);
        ArgumentException.ThrowIfNullOrWhiteSpace(carpetaSemana);
        return new Preparacion
        {
            CandidaturaId = candidaturaId,
            Estado = EstadoPreparacion.EnCola,
            CvPartidaRuta = cvPartidaRuta,
            Stack = stack,
            ConCarta = conCarta,
            CarpetaSemana = carpetaSemana,
            FechaAlta = ahoraUtc,
            FechaEstado = ahoraUtc
        };
    }

    /// <summary>EnCola → Redactando (paso 1).</summary>
    public void EmpezarRedaccion(DateTime ahoraUtc)
    {
        Exigir(EstadoPreparacion.EnCola);
        Inicio = ahoraUtc;
        EmpezarPaso(EstadoPreparacion.Redactando, ahoraUtc);
    }

    /// <summary>
    /// Redactando o Corrigiendo → Revisando: los documentos de esta vuelta están escritos y cumplen las reglas de la app.
    /// Guarda lo que cuenta el redactor (sustituye a lo de la vuelta anterior).
    /// </summary>
    public void PasarARevision(DateTime ahoraUtc, string? cambiosJson, string? puentesJson, string? dudasJson)
    {
        Exigir(EstadoPreparacion.Redactando, EstadoPreparacion.Corrigiendo);
        CambiosJson = cambiosJson;
        PuentesJson = puentesJson;
        DudasJson = dudasJson;
        EmpezarPaso(EstadoPreparacion.Revisando, ahoraUtc);
    }

    /// <summary>
    /// Lista o ConFallos (con fallos del revisor) → Revisando: revisa otra vez los documentos de la vuelta actual (tras
    /// cambiar el prompt del revisor, por ejemplo). Es un paso nuevo, pero la vuelta no cambia. Recuerda a qué estado volver
    /// si la revisión falla o se cancela (<see cref="EstadoAntesDeRevisar"/>); hasta que termine, el veredicto y el informe
    /// siguen siendo los de antes.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No se puede (<see cref="CodigosPreparacion.NoRevisable"/>).</exception>
    public void VolverARevisar(DateTime ahoraUtc)
    {
        if (!PuedeVolverARevisar) throw new ReglaNegocioException(MensajeNoRevisable, CodigosPreparacion.NoRevisable);
        var antes = Estado;
        EmpezarPaso(EstadoPreparacion.Revisando, ahoraUtc);
        EstadoAntesDeRevisar = antes;
    }

    /// <summary>Revisando → Lista: el revisor no encuentra fallos. El veredicto nuevo manda: ya no es «aceptada por Eduardo».</summary>
    /// <param name="informeJson">La revisión (sin fallos; puede traer sugerencias).</param>
    public void Aprobar(DateTime ahoraUtc, string? informeJson)
    {
        Exigir(EstadoPreparacion.Revisando);
        Veredicto = VeredictoRevision.Lista;
        InformeRevisorJson = informeJson;
        FallosDeReglas = false;
        AceptadaPorEduardo = false;
        EstadoAntesDeRevisar = null;
        Reposar(EstadoPreparacion.Lista, ahoraUtc);
    }

    /// <summary>
    /// Hay fallos: del revisor (desde Revisando) o de las reglas de la app, que no llegan al revisor (desde Redactando o
    /// Corrigiendo). Si <see cref="QuedanCorrecciones"/>, pasa a Corrigiendo con una vuelta más; si no, queda en ConFallos.
    /// En una revisión otra vez (<see cref="RevisandoOtraVez"/>) queda siempre en ConFallos: no corrige sola, decide Eduardo.
    /// </summary>
    /// <param name="corregibles">false si alguno de los fallos no se arregla cambiando tramos (está en uno fijo): otra
    /// vuelta no serviría, así que queda en ConFallos aunque queden correcciones, y la vuelta no sube.</param>
    /// <returns>El estado en el que queda: Corrigiendo o ConFallos.</returns>
    public EstadoPreparacion AnotarFallos(DateTime ahoraUtc, string informeJson, bool corregibles = true)
    {
        Exigir(EstadoPreparacion.Redactando, EstadoPreparacion.Revisando, EstadoPreparacion.Corrigiendo);
        FallosDeReglas = Estado != EstadoPreparacion.Revisando;
        Veredicto = VeredictoRevision.Corregir;
        InformeRevisorJson = informeJson;
        AceptadaPorEduardo = false;
        var otraVez = RevisandoOtraVez;
        EstadoAntesDeRevisar = null;
        if (QuedanCorrecciones && corregibles && !otraVez)
        {
            Vuelta++;
            EmpezarPaso(EstadoPreparacion.Corrigiendo, ahoraUtc);
        }
        else
        {
            Reposar(EstadoPreparacion.ConFallos, ahoraUtc);
        }
        return Estado;
    }

    /// <summary>
    /// ConFallos → Lista: Eduardo la da por buena con los fallos del revisor. El veredicto no cambia. Si los fallos son de
    /// las reglas de la app (<see cref="FallosDeReglas"/>) no vale: no hay documentos que publicar.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No está en ConFallos (<see cref="CodigosPreparacion.NoUsableIgualmente"/>), o
    /// la última vuelta no dejó documentos válidos (<see cref="CodigosPreparacion.FallosDeReglas"/>).</exception>
    public void UsarIgualmente(DateTime ahoraUtc)
    {
        if (Estado != EstadoPreparacion.ConFallos)
            throw new ReglaNegocioException(MensajeNoUsableIgualmente, CodigosPreparacion.NoUsableIgualmente);
        if (FallosDeReglas)
            throw new ReglaNegocioException(MensajeFallosDeReglas, CodigosPreparacion.FallosDeReglas);
        AceptadaPorEduardo = true;
        // Decidida a mano: el aviso de una revisión otra vez anterior ya no viene a cuento.
        AvisoRevision = null;
        Reposar(EstadoPreparacion.Lista, ahoraUtc);
    }

    /// <summary>
    /// Desde Error, vuelve al estado en el que falló para repetir ese paso (la vuelta no cambia). Desde ConFallos, pasa a
    /// Corrigiendo con una corrección más de las automáticas («Corregir otra vez»). Si falló al publicar, no
    /// hay paso que repetir: eso es <see cref="ReintentarPublicacion"/>.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No está en Error ni en ConFallos, o falló al publicar
    /// (<see cref="CodigosPreparacion.Cambiada"/>: quien la reintenta la ha leído antes de que fallara así).</exception>
    public void Reintentar(DateTime ahoraUtc)
    {
        switch (Estado)
        {
            case EstadoPreparacion.Error when FalloAlPublicar:
                throw new ReglaNegocioException(MensajeOtroPaso, CodigosPreparacion.Cambiada);
            case EstadoPreparacion.Error:
                var vuelve = EstadoAlFallar ?? EstadoPreparacion.EnCola;
                Error = null;
                EstadoAlFallar = null;
                if (vuelve == EstadoPreparacion.EnCola)
                {
                    Estado = EstadoPreparacion.EnCola;
                    FechaEstado = ahoraUtc;
                    Fin = null;
                }
                else
                {
                    EmpezarPaso(vuelve, ahoraUtc);
                }
                break;
            case EstadoPreparacion.ConFallos:
                CorreccionesExtra++;
                Vuelta++;
                EmpezarPaso(EstadoPreparacion.Corrigiendo, ahoraUtc);
                break;
            default:
                throw new ReglaNegocioException(MensajeNoReintentable, CodigosPreparacion.NoReintentable);
        }
    }

    /// <summary>
    /// Revisando → Error: el revisor la da por buena (como <see cref="Aprobar"/>: el veredicto Lista y su informe quedan
    /// guardados), pero sus documentos no se han podido publicar. <see cref="EstadoAlFallar"/> queda en Lista: lo que falta
    /// es solo publicarlos (<see cref="ReintentarPublicacion"/>), sin volver a revisar.
    /// </summary>
    public void FallarAlPublicar(DateTime ahoraUtc, string? informeJson, string error)
    {
        Exigir(EstadoPreparacion.Revisando);
        Veredicto = VeredictoRevision.Lista;
        InformeRevisorJson = informeJson;
        FallosDeReglas = false;
        AceptadaPorEduardo = false;
        EstadoAntesDeRevisar = null;
        EstadoAlFallar = EstadoPreparacion.Lista;
        Error = Textos.Recortar(error, LargoError);
        Reposar(EstadoPreparacion.Error, ahoraUtc);
    }

    /// <summary>Falló al publicar los documentos de una revisión aprobada (<see cref="FallarAlPublicar"/>).</summary>
    public bool FalloAlPublicar => EsFalloAlPublicar(Estado, EstadoAlFallar);

    /// <summary><see cref="FalloAlPublicar"/> a partir del estado y de <see cref="EstadoAlFallar"/> (para consultas que no cargan la entidad).</summary>
    public static bool EsFalloAlPublicar(EstadoPreparacion estado, EstadoPreparacion? estadoAlFallar) =>
        estado == EstadoPreparacion.Error && estadoAlFallar == EstadoPreparacion.Lista;

    /// <summary>
    /// Error (al publicar) → Lista: sus documentos ya se han podido publicar. No es un paso: no cambia el paso ni la vuelta.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No ha fallado al publicar (<see cref="CodigosPreparacion.NoReintentable"/>).</exception>
    public void ReintentarPublicacion(DateTime ahoraUtc)
    {
        if (!FalloAlPublicar) throw new ReglaNegocioException(MensajeNoReintentable, CodigosPreparacion.NoReintentable);
        Error = null;
        EstadoAlFallar = null;
        Reposar(EstadoPreparacion.Lista, ahoraUtc);
    }

    /// <summary>
    /// En Lista, cambia el informe de la revisión sin cambiar de estado: al dar por corregido a mano un documento
    /// («Ya lo he corregido»), sus avisos de «revisar a mano» se quitan.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No está en Lista (<see cref="CodigosPreparacion.Cambiada"/>).</exception>
    public void CambiarInformeLista(string? informeJson)
    {
        if (Estado != EstadoPreparacion.Lista) throw new ReglaNegocioException(MensajeOtroPaso, CodigosPreparacion.Cambiada);
        InformeRevisorJson = informeJson;
        AvisoRevision = null;
    }

    /// <summary>
    /// Cualquier estado de trabajo → Error, con el mensaje para Eduardo. Recuerda en qué estado falló. En una revisión otra
    /// vez no hay nada que repetir: vuelve como estaba, con el mensaje en <see cref="AvisoRevision"/> (<see cref="VolverDeRevisar"/>).
    /// </summary>
    public void Fallar(DateTime ahoraUtc, string error)
    {
        ExigirActiva();
        if (VolverDeRevisar(ahoraUtc, error)) return;
        EstadoAlFallar = Estado;
        Error = Textos.Recortar(error, LargoError);
        Reposar(EstadoPreparacion.Error, ahoraUtc);
    }

    /// <summary>Cualquier estado de trabajo → Cancelada. En una revisión otra vez, vuelve como estaba (<see cref="VolverDeRevisar"/>).</summary>
    public void Cancelar(DateTime ahoraUtc)
    {
        ExigirActiva();
        if (VolverDeRevisar(ahoraUtc, MensajeRevisionCancelada)) return;
        Reposar(EstadoPreparacion.Cancelada, ahoraUtc);
    }

    /// <summary>
    /// Si está revisando otra vez, la deja en <see cref="EstadoAntesDeRevisar"/> (Lista o ConFallos, con el veredicto y el
    /// informe de antes, que no se han tocado) y apunta <paramref name="aviso"/> en <see cref="AvisoRevision"/>.
    /// </summary>
    /// <returns>Si estaba revisando otra vez.</returns>
    private bool VolverDeRevisar(DateTime ahoraUtc, string aviso)
    {
        if (EstadoAntesDeRevisar is not { } antes) return false;
        EstadoAntesDeRevisar = null;
        AvisoRevision = Textos.Recortar(aviso, LargoError);
        Reposar(antes, ahoraUtc);
        return true;
    }

    /// <summary>Suma el coste de un paso, en cualquier estado (el de un paso que falla o se cancela llega después).</summary>
    /// <exception cref="ArgumentOutOfRangeException">Coste negativo.</exception>
    public void SumarCoste(decimal costeUsd)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(costeUsd);
        CosteUsd += costeUsd;
    }

    private void EmpezarPaso(EstadoPreparacion estado, DateTime ahoraUtc)
    {
        Estado = estado;
        Paso++;
        AvisoRevision = null;
        FechaEstado = ahoraUtc;
        Fin = null;
    }

    private void Reposar(EstadoPreparacion estado, DateTime ahoraUtc)
    {
        Estado = estado;
        FechaEstado = ahoraUtc;
        Fin = ahoraUtc;
    }

    private void Exigir(params ReadOnlySpan<EstadoPreparacion> estados)
    {
        if (!estados.Contains(Estado)) throw NoSePuede();
    }

    private void ExigirActiva()
    {
        if (!EsActiva) throw NoSePuede();
    }

    private ReglaNegocioException NoSePuede() => EsActiva
        ? new ReglaNegocioException(MensajeOtroPaso, CodigosPreparacion.Cambiada)
        : new ReglaNegocioException(MensajeTerminada, CodigosPreparacion.NoActiva);
}
