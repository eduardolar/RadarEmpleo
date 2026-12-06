using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Agentes;

/// <summary>Dónde trabaja Claude en una tarea.</summary>
public enum CarpetaTrabajo
{
    /// <summary>La carpeta Curriculum (solo puede leer o escribir lo que dejen sus reglas).</summary>
    Curriculum,
    /// <summary>Una carpeta vacía de la ejecución, <c>ejecuciones\&lt;id&gt;\</c>.</summary>
    Ejecucion
}

/// <summary>
/// Lo fijo de una tarea: presupuesto, tiempo, carpeta y herramientas. Vive en código: el cliente nunca lo cambia, y de la
/// configuración solo sale el modelo de ExtraerRegistro, el de Rastreo, el de Redactar, el de Revisar, el de MejorarPerfil, el de ResponderFormulario, el de PrepararEntrevista, el de MejorarLinkedIn y el de MensajeReclutador (<see cref="OpcionesEjecutor.ModeloExtraerRegistro"/>,
/// <see cref="OpcionesEjecutor.ModeloRastreo"/>, <see cref="OpcionesEjecutor.ModeloRedactar"/>, <see cref="OpcionesEjecutor.ModeloRevisar"/>, <see cref="OpcionesEjecutor.ModeloMejorarPerfil"/>, <see cref="OpcionesEjecutor.ModeloResponderFormulario"/>, <see cref="OpcionesEjecutor.ModeloPrepararEntrevista"/>, <see cref="OpcionesEjecutor.ModeloMejorarLinkedIn"/>, <see cref="OpcionesEjecutor.ModeloMensajeReclutador"/>, con <see cref="ConModelo"/>), que no da más presupuesto, tiempo ni herramientas. En las listas, las marcas <see cref="DefinicionesTareas.MarcaNombreInforme"/> y
/// <see cref="DefinicionesTareas.MarcaCarpetaDatos"/> las sustituye <see cref="ConstructorArgumentos"/>.
/// </summary>
/// <param name="Herramientas">El valor de <c>--tools</c> ("" para ninguna).</param>
/// <param name="Permitidas">El de <c>--allowedTools</c>, o null para no pasarlo.</param>
/// <param name="Denegadas">El de <c>--disallowedTools</c>, o null para no pasarlo.</param>
/// <param name="Modelo">El de <c>--model</c>, o null para el de por defecto.</param>
/// <param name="PresupuestoUsd">El de toda la ejecución: lo que se reserva al encolar y, si va por partes, la suma de todas.</param>
/// <param name="TiempoMaximo">El de toda la ejecución (también por partes): la caducidad del bloqueo sale de él.</param>
/// <param name="SalidaConDatosPersonales">Lo que responde son datos de Eduardo (las líneas de su registro): el log no guarda
/// la salida, solo su tamaño, su hash, el subtype, el coste y los turnos.</param>
/// <param name="Partes">Si la tarea puede lanzarse en varias consultas a Claude, en serie y dentro de la misma ejecución
/// (<see cref="PreparacionTarea.ConClaude(IReadOnlyList{PeticionClaude})"/>); null si va siempre de una vez.</param>
public sealed record DefinicionTarea(
    TareaAgente Tarea,
    decimal PresupuestoUsd,
    TimeSpan TiempoMaximo,
    CarpetaTrabajo Carpeta,
    string Herramientas,
    string? Permitidas,
    string? Denegadas,
    string? Modelo,
    string NombrePrompt,
    bool SalidaConDatosPersonales = false,
    PartesTarea? Partes = null)
{
    /// <summary>La misma tarea con el modelo de la configuración; si viene vacío, el de la definición.</summary>
    public DefinicionTarea ConModelo(string? configurado) =>
        string.IsNullOrWhiteSpace(configurado) ? this : this with { Modelo = configurado.Trim() };

    /// <summary>
    /// El presupuesto de cada una de <paramref name="partes"/> partes: el total repartido (redondeado hacia abajo al
    /// céntimo) y como mucho <see cref="PartesTarea.PresupuestoMaximoParte"/>. Así la suma nunca pasa del total. Sin
    /// <see cref="Partes"/>, el total.
    /// </summary>
    /// <exception cref="ReglaNegocioException">El reparto no llega a un céntimo por parte
    /// (<see cref="MensajesEjecucion.PresupuestoNoLlegaParaLasPartes"/>).</exception>
    public decimal PresupuestoParte(int partes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(partes);
        if (Partes is null) return PresupuestoUsd;
        var parte = Math.Min(Partes.PresupuestoMaximoParte, Math.Floor(PresupuestoUsd * 100 / partes) / 100);
        return parte > 0 ? parte : throw new ReglaNegocioException(MensajesEjecucion.PresupuestoNoLlegaParaLasPartes);
    }

    /// <summary>
    /// Las peticiones que ha preparado el manejador caben en la tarea: una sola siempre (como antes de las partes); varias,
    /// solo si la tarea va por partes, no pasan de <see cref="PartesTarea.MaximoPartes"/>, cada una lleva su
    /// <c>--max-budget-usd</c> y ni la suma de los tiempos ni la de los presupuestos pasan de los de la tarea (el bloqueo
    /// caduca con <see cref="TiempoMaximo"/> y al encolar se reserva <see cref="PresupuestoUsd"/>).
    /// </summary>
    public bool CabenLasPartes(IReadOnlyList<PeticionClaude> peticiones)
    {
        if (peticiones.Count <= 1) return true;
        if (Partes is null || peticiones.Count > Partes.MaximoPartes) return false;
        if (peticiones.Aggregate(TimeSpan.Zero, (suma, p) => suma + p.TiempoMaximo) > TiempoMaximo) return false;
        var presupuestos = peticiones.Select(p => ConstructorArgumentos.PresupuestoDe(p.Argumentos)).ToList();
        return presupuestos.All(p => p is > 0) && presupuestos.Sum() <= PresupuestoUsd;
    }

    /// <summary>El tiempo máximo de cada parte: el total repartido y como mucho <see cref="PartesTarea.TiempoMaximoParte"/>. Sin <see cref="Partes"/>, el total.</summary>
    public TimeSpan TiempoParte(int partes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(partes);
        if (Partes is null) return TiempoMaximo;
        var repartido = TimeSpan.FromTicks(TiempoMaximo.Ticks / partes);
        return repartido < Partes.TiempoMaximoParte ? repartido : Partes.TiempoMaximoParte;
    }
}

/// <summary>Cómo se reparte en consultas una tarea que lee un texto largo (decisión de Eduardo del 24/11).</summary>
/// <param name="LargoParte">Lo que mide como mucho el texto de cada parte en el prompt.</param>
/// <param name="MaximoPartes">Con más partes no se lanza.</param>
/// <param name="PresupuestoMaximoParte">El tope de <c>--max-budget-usd</c> de una parte, aunque el reparto dé más.</param>
/// <param name="TiempoMaximoParte">El tiempo máximo de una parte, aunque el reparto dé más.</param>
public sealed record PartesTarea(int LargoParte, int MaximoPartes, decimal PresupuestoMaximoParte, TimeSpan TiempoMaximoParte);

/// <summary>
/// Las tres tareas de la F7 (apartado 4.4 del plan, con lo que fijó el paso 0). AnalizarEncaje y ExtraerRegistro van
/// sin ninguna herramienta (<c>--tools ""</c>): la app les da todo en el prompt (decisión de Eduardo del 14/11: la app
/// descarga la oferta en la F7b y el agente no abre webs ni lee archivos). Rastreo (F7c, decisiones de Eduardo del 29/11)
/// tampoco lee archivos: no tiene Read, Grep ni Glob, y el perfil y las ofertas ya vistas le llegan como DATOS en el
/// prompt (<see cref="PromptRastreo"/>). Busca con WebSearch, abre con WebFetch solo los dominios de
/// <see cref="DominiosRastreo"/> y solo puede escribir su informe. Aunque no lea, se le siguen denegando
/// <c>~/.claude</c>, la carpeta de datos de la app, <c>appsettings*.json</c> y las carpetas personales, por si una versión
/// de Claude le diera una herramienta de lectura. Ninguna tarea tiene Bash, Agent ni Skill. Redactar y Revisar (F8) van
/// también sin ninguna herramienta, como MejorarPerfil (F14b), ResponderFormulario (F10b), PrepararEntrevista (F15), MejorarLinkedIn y MensajeReclutador (F16). RellenarEnvio y ConfirmarEnvio todavía no tienen definición.
/// </summary>
public static class DefinicionesTareas
{
    /// <summary>Se sustituye por <c>rastreo_AAAA-MM-DD(_N).md</c>.</summary>
    public const string MarcaNombreInforme = "<nombre>";

    /// <summary>Se sustituye por la carpeta de datos de la app en la forma de las reglas de Claude (<c>//c/Users/…</c>).</summary>
    public const string MarcaCarpetaDatos = "<datos>";

    /// <summary>Lo que ninguna tarea puede leer, aunque esté dentro de su carpeta de trabajo.</summary>
    public const string LecturasDenegadas =
        $"Read(~/.claude/**),Read({MarcaCarpetaDatos}/**),Read(./**/appsettings*.json),Read(./Documentos personales/**),Read(./Marca personal/**)";

    // Sin herramientas: el texto de la oferta (descargado por la app en la F7b), el perfil y el CV van como DATOS en el
    // prompt. Trabaja en su carpeta vacía de ejecución, como ExtraerRegistro.
    public static readonly DefinicionTarea AnalizarEncaje = new(
        TareaAgente.AnalizarEncaje, 0.50m, TimeSpan.FromMinutes(5), CarpetaTrabajo.Ejecucion,
        Herramientas: "",
        Permitidas: null,
        Denegadas: null,
        Modelo: null,
        NombrePrompt: "analizar-encaje");

    // Por partes (decisión de Eduardo del 24/11, tras cortarse a los 10 min la prueba B con unos 64 KB de texto libre): hasta
    // 6 partes de unos 16.000 caracteres. Con «haiku» (decisión del 24/11, tras cortarse la prueba B2 por presupuesto en la
    // primera parte con «sonnet»); se cambia con Agentes:ModeloExtraerRegistro. Con la salida corta (solo el número de línea
    // y lo que hay que interpretar), 1,50 y 30 min en total y como mucho 0,50 y 5 min cada una: con 4 partes, 0,37 y 5 min;
    // con 6, 0,25 y 5 min. El bloqueo caduca a los 35 min. El corte por presupuesto no ahorra nada (llega tras el turno, que
    // se paga entero), así que los topes llevan margen.
    public static readonly DefinicionTarea ExtraerRegistro = new(
        TareaAgente.ExtraerRegistro, 1.50m, TimeSpan.FromMinutes(30), CarpetaTrabajo.Ejecucion,
        Herramientas: "",
        Permitidas: null,
        Denegadas: null,
        Modelo: "claude-haiku-5-5",
        NombrePrompt: "extraer-registro",
        SalidaConDatosPersonales: true,
        Partes: new PartesTarea(LargoParte: 16_000, MaximoPartes: 6, PresupuestoMaximoParte: 0.50m, TiempoMaximoParte: TimeSpan.FromMinutes(5)));

    // F7c (decisiones de Eduardo del 29/11): un solo agente con su prompt, sin Read, Grep, Glob ni ToolSearch. WebSearch
    // libre; WebFetch nunca suelto, siempre con «domain:» y solo en los de DominiosRastreo (sin LinkedIn). Escribe solo su
    // informe: «Edit(...)» es la regla que cubre Write (paso 0, C6). Sin MCP por --strict-mcp-config. El modelo se cambia
    // con Agentes:ModeloRastreo. Las webs que Claude abre sin preguntar (WebsPreaprobadasClaude) van
    // denegadas una a una: si no, WebFetch las abriría aunque no estén en la lista.
    public static readonly DefinicionTarea Rastreo = new(
        TareaAgente.Rastreo, 3.00m, TimeSpan.FromMinutes(30), CarpetaTrabajo.Curriculum,
        Herramientas: "Write,WebFetch,WebSearch",
        Permitidas: $"WebSearch,{DominiosRastreo.ReglasWebFetch},Edit(./rastreos/{MarcaNombreInforme})",
        Denegadas: $"Bash,NotebookEdit,Agent,Skill,Edit(./ofertas-enviadas.md),Edit(./perfil-busqueda.md),{LecturasDenegadas},"
            + DominiosRastreo.ReglasWebFetchDenegadas,
        Modelo: null,
        NombrePrompt: "rastreo");

    // F8 (decisiones de Eduardo del 30/11): sin ninguna herramienta, como AnalizarEncaje. La oferta, el análisis de encaje,
    // el perfil y los tramos del CV y de la carta le llegan como DATOS en el prompt (PromptRedactar); Claude solo propone
    // textos por tramo y la app escribe el .docx y el PDF. Lo que responde son textos del CV de Eduardo: el log no guarda la
    // salida. El modelo se cambia con Agentes:ModeloRedactar.
    public static readonly DefinicionTarea Redactar = new(
        TareaAgente.Redactar, 1.00m, TimeSpan.FromMinutes(8), CarpetaTrabajo.Ejecucion,
        Herramientas: "",
        Permitidas: null,
        Denegadas: null,
        Modelo: null,
        NombrePrompt: "redactar",
        SalidaConDatosPersonales: true);

    // F8 (decisiones de Eduardo del 30/11): sin ninguna herramienta, como Redactar. La ficha, la oferta, el análisis, el
    // perfil, los tramos del CV de partida y los del CV y la carta ya redactados le llegan como DATOS en el prompt
    // (PromptRevisar), y solo responde un veredicto con fallos citados letra a letra (SalidaRevisar los comprueba). Las
    // citas son textos del CV de Eduardo: el log no guarda la salida. Con el modelo por defecto; «sonnet» solo si una
    // prueba real demuestra que caza los datos inventados igual (decisión 7): se cambia con Agentes:ModeloRevisar.
    public static readonly DefinicionTarea Revisar = new(
        TareaAgente.Revisar, 0.50m, TimeSpan.FromMinutes(5), CarpetaTrabajo.Ejecucion,
        Herramientas: "",
        Permitidas: null,
        Denegadas: null,
        Modelo: null,
        NombrePrompt: "revisar",
        SalidaConDatosPersonales: true);

    // F14b (plan del 30/11): sin ninguna herramienta, como Redactar. El perfil de búsqueda, con sus líneas numeradas, y las
    // candidaturas más recientes le llegan como DATOS en el prompt; solo responde propuestas por número de línea (la app
    // pone el «antes» y la persona acepta una a una), nunca escribe el perfil. Lo que responde son textos del perfil de
    // Eduardo: el log no guarda la salida. El modelo se cambia con Agentes:ModeloMejorarPerfil.
    public static readonly DefinicionTarea MejorarPerfil = new(
        TareaAgente.MejorarPerfil, 1.00m, TimeSpan.FromMinutes(10), CarpetaTrabajo.Ejecucion,
        Herramientas: "",
        Permitidas: null,
        Denegadas: null,
        Modelo: null,
        NombrePrompt: "mejorar-perfil",
        SalidaConDatosPersonales: true);

    // F10b (decisiones de Eduardo del 05/12): sin ninguna herramienta, como AnalizarEncaje. Las preguntas pegadas, la ficha, el
    // CV de la solicitud, el perfil y las respuestas habituales le llegan como DATOS en el prompt (PromptResponderFormulario),
    // y solo responde una propuesta por pregunta con su cita, que SalidaResponderFormulario comprueba. Lo que responde son
    // datos de Eduardo: el log no guarda la salida. Con «sonnet»; se cambia con Agentes:ModeloResponderFormulario.
    public static readonly DefinicionTarea ResponderFormulario = new(
        TareaAgente.ResponderFormulario, 0.30m, TimeSpan.FromMinutes(3), CarpetaTrabajo.Ejecucion,
        Herramientas: "",
        Permitidas: null,
        Denegadas: null,
        Modelo: "sonnet",
        NombrePrompt: "responder-formulario",
        SalidaConDatosPersonales: true);

    // F15 (plan aprobado por Eduardo el 06/12): sin ninguna herramienta, como Redactar. La ficha, la oferta (pegada o
    // descargada por la app), el análisis de encaje, el perfil, el CV y la carta que se mandaron le llegan como DATOS en el
    // prompt (PromptPrepararEntrevista), y solo responde la guía con sus citas, que comprueba SalidaPrepararEntrevista; la
    // app escribe el .md y el PDF. Lo que responde habla de Eduardo: el log no guarda la salida. Con el modelo por
    // defecto; se cambia con Agentes:ModeloPrepararEntrevista.
    public static readonly DefinicionTarea PrepararEntrevista = new(
        TareaAgente.PrepararEntrevista, 1.00m, TimeSpan.FromMinutes(8), CarpetaTrabajo.Ejecucion,
        Herramientas: "",
        Permitidas: null,
        Denegadas: null,
        Modelo: null,
        NombrePrompt: "preparar-entrevista",
        SalidaConDatosPersonales: true);

    // F16a (plan del 06/12): sin ninguna herramienta ni MCP, como MejorarPerfil. Lo que Eduardo pega de su LinkedIn, el CV
    // que elige y el perfil le llegan como DATOS en el prompt; solo responde propuestas «después» por apartado con las frases
    // en que se apoyan (la app pone el «antes» y las comprueba). Nunca abre LinkedIn: la app tampoco. Lo que responde son
    // textos del perfil de Eduardo: el log no guarda la salida. El modelo se cambia con Agentes:ModeloMejorarLinkedIn.
    public static readonly DefinicionTarea MejorarLinkedIn = new(
        TareaAgente.MejorarLinkedIn, 0.60m, TimeSpan.FromMinutes(6), CarpetaTrabajo.Ejecucion,
        Herramientas: "",
        Permitidas: null,
        Denegadas: null,
        Modelo: null,
        NombrePrompt: "mejorar-linkedin",
        SalidaConDatosPersonales: true);

    // F16b (plan del 06/12): sin ninguna herramienta ni MCP. La ficha, el análisis, la oferta, el perfil, el CV y lo que
    // añade Eduardo (tipo, nombre y comentario) le llegan como DATOS en el prompt; solo responde la nota de conexión y el
    // mensaje, que Eduardo copia y manda él. Datos de Eduardo: el log no guarda la salida. Con «sonnet»; se cambia con
    // Agentes:ModeloMensajeReclutador.
    public static readonly DefinicionTarea MensajeReclutador = new(
        TareaAgente.MensajeReclutador, 0.20m, TimeSpan.FromMinutes(3), CarpetaTrabajo.Ejecucion,
        Herramientas: "",
        Permitidas: null,
        Denegadas: null,
        Modelo: "sonnet",
        NombrePrompt: "mensaje-reclutador",
        SalidaConDatosPersonales: true);

    /// <summary>Las que tienen definición.</summary>
    public static readonly IReadOnlyList<DefinicionTarea> Todas =
        [AnalizarEncaje, ExtraerRegistro, Rastreo, Redactar, Revisar, MejorarPerfil, ResponderFormulario, PrepararEntrevista,
         MejorarLinkedIn, MensajeReclutador];

    /// <summary>La definición de una tarea, o null si todavía no tiene (F9-F10).</summary>
    public static DefinicionTarea? De(TareaAgente tarea) => Todas.FirstOrDefault(d => d.Tarea == tarea);
}
