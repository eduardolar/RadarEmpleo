namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Los mensajes para Eduardo cuando una ejecución no sale. Sin nombres de tipos ni detalles técnicos (esos van al log)
/// y sin dólares: Claude Code va con su suscripción, así que se habla de «uso estimado» (decisión del 14/11/2026). Por
/// dentro los topes siguen en el equivalente en USD que devuelve Claude.
/// </summary>
public static class MensajesEjecucion
{
    public const string NoInstalado = "No se encuentra Claude Code en este PC. Instálalo o abre la app en el PC donde lo tengas.";
    public const string SalidaNoValida = "Claude ha respondido en un formato que la app no entiende. Reintentarla suele bastar.";
    public const string ErrorDeClaude = "Claude ha devuelto un error. Prueba a reintentarla en un rato.";
    public const string LimiteDeUso = "Se ha llegado al límite de uso de Claude. Reintenta cuando se restablezca.";
    public const string Inesperado = "Algo ha fallado al lanzar Claude. Vuelve a intentarlo y, si se repite, reinicia la app.";
    public const string SinManejador = "Esta tarea todavía no se puede lanzar desde la app.";
    public const string Cancelada = "Cancelada.";

    /// <summary>Otra copia de la API (otra ventana, otro arranque) tiene la cola de esta base de datos.</summary>
    public const string OtraCopiaLlevaLaCola =
        "RadarEmpleo ya está abierto en otra ventana y es esa la que usa Claude. Sigue en esa ventana, o ciérrala y vuelve a intentarlo en un momento.";

    /// <summary>La cola todavía no ha arrancado (o se está cerrando).</summary>
    public const string ColaSinArrancar = "Los agentes todavía no están listos. Vuelve a intentarlo en un momento.";

    /// <summary>No se puede abrir el archivo de exclusión junto a la base de datos.</summary>
    public static string SinExclusion(string detalle) =>
        $"No se pueden usar los agentes: el archivo de control junto a la base de datos {detalle}.";

    /// <summary>Error cuando una ejecución se pasa del tope de uso de su tarea (<c>--max-budget-usd</c>).</summary>
    public const string TopeTarea = "Ha llegado al tope de uso de esta tarea y se ha parado. Si la reintentas, puede usar otra vez lo mismo de tu tope.";

    /// <summary>Una tarea por partes que se ha preparado con más partes, más tiempo o más uso de los que tiene: no se lanza.</summary>
    public const string PartesNoCaben =
        "Esta tarea se ha preparado en partes que no caben en su tiempo o en su tope de uso, así que no se ha lanzado. Es un fallo de la app: avísalo.";

    /// <summary>El tope de uso de la tarea, repartido entre sus partes, no llega ni a un céntimo por parte.</summary>
    public const string PresupuestoNoLlegaParaLasPartes =
        "El tope de uso de esta tarea no da para repartirlo entre todas sus partes, así que no se ha lanzado.";

    /// <summary>El siguiente paso de una preparación de CV y carta no cabe en su tope de uso (<see cref="OpcionesEjecutor.TopePreparacionUsd"/>).</summary>
    public const string TopePreparacion =
        "Esta preparación ha llegado a su tope de uso estimado y se ha parado para que no gaste más. Si quieres seguir, pide una nueva.";

    /// <summary>Una ejecución que es un paso de una preparación no se reintenta suelta: la reintenta la preparación.</summary>
    public const string PasoDePreparacion =
        "Esta ejecución es un paso de la preparación del CV y la carta: reinténtala desde la preparación, en la ficha de la candidatura.";

    /// <summary>Error al encolar o al empezar cuando ya no cabe en el tope de uso de hoy.</summary>
    public const string TopeDiario = "Has llegado al tope de uso estimado de hoy. Mañana se puede volver a lanzar.";

    /// <summary>El mensaje de un fallo de Claude en una tarea con ese tiempo máximo.</summary>
    public static string De(FalloClaude fallo, TimeSpan tiempoMaximo) => fallo switch
    {
        FalloClaude.NoInstalado => NoInstalado,
        FalloClaude.TiempoAgotado => $"Ha tardado más de {Duracion(tiempoMaximo)} y se ha parado. Reinténtala; si se repite, prueba más tarde.",
        FalloClaude.PresupuestoAgotado => TopeTarea,
        FalloClaude.SalidaNoValida => SalidaNoValida,
        FalloClaude.Cancelado => Cancelada,
        FalloClaude.LimiteDeUso => LimiteDeUso,
        _ => ErrorDeClaude
    };

    /// <summary>
    /// Error cuando el bloqueo compartido sigue ocupado después de la espera máxima. <paramref name="quien"/> es el nombre
    /// para enseñar (<see cref="RadarEmpleo.Domain.BloqueoEjecucion.NombreVisible"/>), nunca el texto del archivo.
    /// </summary>
    public static string BloqueoDemasiadoTiempo(string quien) =>
        $"Ha esperado una hora y {quien} sigue usando Claude. Reintenta cuando termine.";

    /// <summary>«5 min», «90 s», «1 h 2 min».</summary>
    public static string Duracion(TimeSpan tiempo)
    {
        if (tiempo.TotalSeconds < 60) return $"{(int)tiempo.TotalSeconds} s";
        if (tiempo.TotalHours < 1)
            return tiempo.Seconds == 0 ? $"{(int)tiempo.TotalMinutes} min" : $"{(int)tiempo.TotalMinutes} min {tiempo.Seconds} s";
        return tiempo.Minutes == 0 ? $"{(int)tiempo.TotalHours} h" : $"{(int)tiempo.TotalHours} h {tiempo.Minutes} min";
    }
}
