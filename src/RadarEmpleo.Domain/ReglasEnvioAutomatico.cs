using System.Globalization;

namespace RadarEmpleo.Domain;

/// <summary>
/// Lo que mira <see cref="ReglasEnvioAutomatico.Evaluar"/> de un envío automático por correo (F11): el servicio lo carga y
/// lo calcula (las dudas y los avisos de «revisar a mano» salen del JSON de la preparación; los hashes, de releer los PDF)
/// y aquí solo hay datos. Las horas, en UTC.
/// </summary>
public sealed record ContextoAutomatico
{
    public required DateTime AhoraUtc { get; init; }

    // La instalación y los ajustes

    /// <summary><c>Envio:AutomaticoPermitido</c> en la configuración (el primer interruptor, false por defecto).</summary>
    public required bool PermitidoEnConfiguracion { get; init; }
    public required bool EsDemo { get; init; }
    public required AjustesEnvio Ajustes { get; init; }

    // El correo

    /// <summary><c>Correo:SoloACuentaConectada</c>: el modo prueba de la F9, que solo deja enviarse a uno mismo.</summary>
    public required bool SoloACuentaConectada { get; init; }
    /// <summary>La cuenta conectada, o null si no hay ninguna.</summary>
    public required string? CuentaConectada { get; init; }
    /// <summary>Hay un token que vale para esa cuenta (sin él, hay que volver a conectar el correo).</summary>
    public required bool TokenValido { get; init; }
    /// <summary>Los que cuentan para el desbloqueo (<see cref="ReglasEnvioAutomatico.EnviosParaDesbloqueo"/>).</summary>
    public required int EnviosManualesHechos { get; init; }

    // La candidatura y su preparación

    /// <summary>Eduardo marcó «Enviar sola al terminar» al preparar.</summary>
    public required bool EnviarSola { get; init; }
    public required CanalEnvio Canal { get; init; }
    public required EstadoCandidatura EstadoCandidatura { get; init; }
    public required Encaje Encaje { get; init; }
    public required EstadoPreparacion EstadoPreparacion { get; init; }
    /// <summary>El de la última vuelta del revisor.</summary>
    public required VeredictoRevision? Veredicto { get; init; }
    /// <summary>«Usarla igualmente»: Lista con fallos aceptados por Eduardo.</summary>
    public required bool AceptadaPorEduardo { get; init; }
    public required bool FallosDeReglas { get; init; }
    /// <summary>Los avisos del revisor que piden revisar algo a mano.</summary>
    public required int AvisosRevisarAMano { get; init; }
    public required int DudasDelRedactor { get; init; }
    /// <summary>Cuándo quedó Lista la preparación: el margen para cancelar cuenta desde ahí.</summary>
    public required DateTime ListaDesde { get; init; }

    // Los PDF

    public required bool ConCarta { get; init; }
    public required bool HayCv { get; init; }
    public required bool HayCarta { get; init; }
    /// <summary>Los PDF en disco tienen los SHA-256 que dejó la revisión.</summary>
    public required bool AdjuntosIntactos { get; init; }

    // El destino y los duplicados

    /// <summary>La dirección que escribió Eduardo al preparar (nunca de la oferta ni de Claude).</summary>
    public required string? Destino { get; init; }
    /// <summary>Otra candidatura con el mismo enlace normalizado ya se envió.</summary>
    public required bool MismaOfertaYaEnviada { get; init; }
    /// <summary>La última vez que salió una candidatura a la misma empresa (<see cref="ReglasEnvio.UltimaAMismaEmpresa"/>).</summary>
    public required DateTime? UltimoEnvioMismaEmpresa { get; init; }

    // El borrador

    /// <summary>
    /// False al crearlo (todavía no hay borrador: los tres de abajo no cuentan); true al volver a mirarlo: si le faltan
    /// los hashes o la fecha, pasa a manual.
    /// </summary>
    public required bool EsBorradorExistente { get; init; }
    /// <summary>El <see cref="Envio.HashResumen"/> guardado al programarlo.</summary>
    public string? HashProgramado { get; init; }
    /// <summary>El resumen calculado ahora con los PDF releídos (<see cref="Envio.CalcularResumen"/>).</summary>
    public string? HashActual { get; init; }
    /// <summary>Cuándo se creó el borrador automático.</summary>
    public DateTime? EsperandoDesde { get; init; }

    // El gasto y el ritmo

    public required GastoDelDia Gasto { get; init; }
    public required decimal TopeGastoDiario { get; init; }
    /// <summary>Cuándo salieron los envíos automáticos anteriores (los de los últimos días bastan).</summary>
    public required IReadOnlyCollection<DateTime> AutomaticosEnviados { get; init; }
}

/// <summary>Lo que decide <see cref="ReglasEnvioAutomatico.Evaluar"/>.</summary>
public abstract record DecisionAutomatica
{
    private DecisionAutomatica() { }

    /// <summary>Eduardo no lo pidió para esta candidatura: no se crea nada.</summary>
    public sealed record NoPedida : DecisionAutomatica;

    /// <summary>Todo vale y es la hora: sale ya.</summary>
    public sealed record Enviar : DecisionAutomatica;

    /// <summary>Todo vale, pero todavía no: se vuelve a mirar a <paramref name="HoraUtc"/>.</summary>
    /// <param name="Motivo">Por qué espera (el margen, el horario, el límite del día o la separación).</param>
    public sealed record Programar(DateTime HoraUtc, string Motivo) : DecisionAutomatica;

    /// <summary>El primero desde que se activó: queda como borrador normal y lo envía Eduardo (el «ensayo»).</summary>
    public sealed record PrimeraVez : DecisionAutomatica;

    /// <summary>Alguna regla falla: queda como borrador normal con todos los motivos, y nunca sale solo.</summary>
    public sealed record AManual(IReadOnlyList<string> Motivos) : DecisionAutomatica
    {
        /// <summary>Los motivos en un solo texto, para <c>MotivoParada</c>.</summary>
        public string Texto => string.Join(" ", Motivos);
    }

    /// <summary>
    /// El automático está o tiene que quedar en pausa con <paramref name="Motivo"/>: no sale, y si se reanuda y sigue
    /// valiendo, saldría a <paramref name="HoraUtc"/> (o cuando se vuelva a mirar).
    /// </summary>
    public sealed record Pausar(string Motivo, DateTime HoraUtc) : DecisionAutomatica;
}

/// <summary>
/// Las salvaguardas del envío automático por correo (F11, apartado 3.2 del plan): si un envío puede salir solo, cuándo, o
/// por qué no. Lógica pura, sin BD ni reloj. Las reglas que dicen algo malo del envío lo pasan a manual con todos sus
/// motivos; el horario, el límite del día y la separación solo lo retrasan (D3); la pausa, el correo caducado y el tope de
/// gasto lo retienen.
/// </summary>
public static class ReglasEnvioAutomatico
{
    /// <summary>Envíos manuales a otras direcciones que hacen falta para poder activarlo (D4).</summary>
    public const int EnviosParaActivar = 5;
    /// <summary>Margen para cancelar desde que la preparación queda Lista (D2).</summary>
    public const int MinutosMargen = 15;
    /// <summary>Con más de estas horas esperando, pasa a manual (D3).</summary>
    public const int HorasMaximasEsperando = 24;

    public const string MotivoNoPermitido = "El envío automático está apagado en esta instalación.";
    public const string MotivoNoActivo = "El envío automático no está activado en Ajustes.";
    public const string MotivoModoPrueba = "El correo está en modo prueba: solo puede enviarse a tu propia cuenta.";
    public const string MotivoSinCorreo = "Conecta el correo en Ajustes.";
    public const string MotivoNoEsCorreo = "Solo se envía sola por correo.";
    public const string MotivoNoPreparada = "La candidatura ya no está como Preparada.";
    public const string MotivoEncaje = "Solo se envía sola con encaje alto o medio.";
    public const string MotivoPreparacionNoLista = "La preparación no está lista.";
    public const string MotivoVeredicto = "La última revisión no dio el visto bueno.";
    public const string MotivoAceptada = "La aceptaste con fallos («Usarla igualmente»).";
    public const string MotivoFallosDeReglas = "El CV no cumple las reglas de la app.";
    public const string MotivoRevisarAMano = "El revisor pide revisar algo a mano.";
    public const string MotivoDudas = "Quedan dudas del redactor para ti.";
    public const string MotivoSinCv = "Falta el CV en PDF.";
    public const string MotivoSinCarta = "Falta la carta en PDF.";
    public const string MotivoAdjuntosCambiados = "Los PDF han cambiado desde la revisión.";
    public const string MotivoSinDestino = "No escribiste la dirección al preparar.";
    public const string MotivoDestinoNoValido = "La dirección no es válida.";
    public const string MotivoDestinoPropio = "La dirección es la de tu propia cuenta.";
    public const string MotivoMismaOferta = "Esta oferta ya se envió desde otra candidatura.";
    public const string MotivoCambiado = "Lo has cambiado tú.";
    public const string MotivoMuchaEspera = "Llevaba más de un día esperando.";
    /// <summary>El límite diario guardado no está entre 1 y 5 (no ha pasado por <see cref="AjustesEnvio.CambiarLimite"/>).</summary>
    public const string MotivoLimiteNoValido = "El límite diario de Ajustes no es válido.";
    public const string MotivoPrimeraVez = "Es el primer envío automático: revísalo y envíalo tú.";

    public const string EsperaMargen = "Tienes 15 minutos para pararlo.";
    public const string EsperaSeparacion = "Entre dos envíos automáticos pasan al menos 10 minutos.";
    public const string EsperaLimite = "Ya ha salido el límite de envíos automáticos del día.";
    public const string EsperaHorario = "Solo sale sola de 9:00 a 21:00.";

    /// <summary>«Faltan 3 envíos manuales para desbloquearlo» (en singular con 1).</summary>
    public static string MotivoFaltanManuales(int faltan) => faltan == 1
        ? "Falta 1 envío manual para desbloquearlo."
        : $"Faltan {faltan} envíos manuales para desbloquearlo.";

    /// <summary>«El 03/12/2026 ya salió una candidatura a esta empresa: hace menos de 30 días.»</summary>
    public static string MotivoMismaEmpresa(DateTime fechaUtc) => string.Create(CultureInfo.InvariantCulture,
        $"El {Fechas.UtcAMadrid(fechaUtc):dd/MM/yyyy} ya salió una candidatura a esta empresa: "
        + $"hace menos de {ReglasEnvio.DiasAvisoMismaEmpresa} días.");

    /// <summary>
    /// Los envíos que desbloquean el automático (D4): por correo, en modo Manual, Enviada (Outlook lo aceptó o Eduardo dijo
    /// «Sí, salió») y a una dirección que no es la cuenta que lo mandó ni <paramref name="cuentaConectada"/>.
    /// </summary>
    public static int EnviosParaDesbloqueo(IEnumerable<Envio> envios, string? cuentaConectada) =>
        envios.Count(e => e is { Canal: CanalEnvio.Correo, Modo: ModoEnvio.Manual, Estado: EstadoEnvio.Enviada }
                          && !EsLaMisma(e.Destino, e.CuentaRemitente) && !EsLaMisma(e.Destino, cuentaConectada));

    /// <summary>
    /// Decide qué hacer con un envío automático: <see cref="DecisionAutomatica.NoPedida"/> si Eduardo no lo pidió;
    /// <see cref="DecisionAutomatica.AManual"/> con todos los motivos si alguna regla fija falla;
    /// <see cref="DecisionAutomatica.PrimeraVez"/> si es el primero desde que se activó; <see cref="DecisionAutomatica.Pausar"/>
    /// en pausa, con el correo caducado o en el tope de gasto; <see cref="DecisionAutomatica.Programar"/> si aún no es la
    /// hora, y si no, <see cref="DecisionAutomatica.Enviar"/>.
    /// </summary>
    public static DecisionAutomatica Evaluar(ContextoAutomatico c)
    {
        if (!c.EnviarSola) return new DecisionAutomatica.NoPedida();

        var motivos = MotivosFijos(c);
        if (motivos.Count > 0) return new DecisionAutomatica.AManual(motivos);
        if (!c.Ajustes.PrimeroConfirmado) return new DecisionAutomatica.PrimeraVez();

        var (hora, espera) = PrimeraHora(c);
        if (c.Ajustes.Pausado) return new DecisionAutomatica.Pausar(c.Ajustes.MotivoPausa ?? AjustesEnvio.MotivoPausaManual, hora);
        if (!c.TokenValido) return new DecisionAutomatica.Pausar(AjustesEnvio.MotivoPausaCorreo, hora);
        if (c.Gasto.Gastado + c.Gasto.Reservado >= c.TopeGastoDiario)
            return new DecisionAutomatica.Pausar(AjustesEnvio.MotivoPausaGasto, hora);
        return espera is null ? new DecisionAutomatica.Enviar() : new DecisionAutomatica.Programar(hora, espera);
    }

    /// <summary>Lo que dice algo malo del envío o de la instalación: con cualquiera, pasa a manual.</summary>
    private static List<string> MotivosFijos(ContextoAutomatico c)
    {
        var motivos = new List<string>();
        void Si(bool falla, string motivo)
        {
            if (falla) motivos.Add(motivo);
        }

        Si(!c.PermitidoEnConfiguracion || c.EsDemo, MotivoNoPermitido);
        Si(!c.Ajustes.Activo, MotivoNoActivo);
        Si(c.SoloACuentaConectada, MotivoModoPrueba);
        Si(string.IsNullOrWhiteSpace(c.CuentaConectada), MotivoSinCorreo);
        Si(c.EnviosManualesHechos < EnviosParaActivar, MotivoFaltanManuales(EnviosParaActivar - c.EnviosManualesHechos));
        Si(c.Canal != CanalEnvio.Correo, MotivoNoEsCorreo);
        Si(c.EstadoCandidatura != EstadoCandidatura.Preparada, MotivoNoPreparada);
        Si(c.Encaje is not (Encaje.Alto or Encaje.Medio), MotivoEncaje);
        Si(c.EstadoPreparacion != EstadoPreparacion.Lista, MotivoPreparacionNoLista);
        Si(c.Veredicto != VeredictoRevision.Lista, MotivoVeredicto);
        Si(c.AceptadaPorEduardo, MotivoAceptada);
        Si(c.FallosDeReglas, MotivoFallosDeReglas);
        Si(c.AvisosRevisarAMano > 0, MotivoRevisarAMano);
        Si(c.DudasDelRedactor > 0, MotivoDudas);
        Si(!c.HayCv, MotivoSinCv);
        Si(c.ConCarta && !c.HayCarta, MotivoSinCarta);
        Si(!c.AdjuntosIntactos, MotivoAdjuntosCambiados);
        if (MotivoDestino(c.Destino, c.CuentaConectada) is { } destino) motivos.Add(destino);
        Si(c.MismaOfertaYaEnviada, MotivoMismaOferta);
        // También una fecha futura (un reloj adelantado): ante la duda, no sale.
        if (c.UltimoEnvioMismaEmpresa is { } ultimo && ultimo > c.AhoraUtc.AddDays(-ReglasEnvio.DiasAvisoMismaEmpresa))
            motivos.Add(MotivoMismaEmpresa(ultimo));
        if (c.EsBorradorExistente)
        {
            Si(c.HashProgramado is null || c.HashActual is null
               || !string.Equals(c.HashProgramado, c.HashActual, StringComparison.OrdinalIgnoreCase), MotivoCambiado);
            Si(c.EsperandoDesde is not { } desde || c.AhoraUtc - desde > TimeSpan.FromHours(HorasMaximasEsperando), MotivoMuchaEspera);
        }
        // Fuera de 1-5 no ha pasado por CambiarLimite; con 0 o menos, el cálculo de la hora no acabaría nunca.
        Si(c.Ajustes.LimiteDiario is < AjustesEnvio.LimiteMinimo or > AjustesEnvio.LimiteMaximo, MotivoLimiteNoValido);
        return motivos;
    }

    private static string? MotivoDestino(string? destino, string? cuenta)
    {
        if (string.IsNullOrWhiteSpace(destino)) return MotivoSinDestino;
        string valido;
        try
        {
            valido = ValidacionCorreo.Destino(destino, obligatoria: true);
        }
        catch (ValidacionException)
        {
            return MotivoDestinoNoValido;
        }
        return EsLaMisma(valido, cuenta) ? MotivoDestinoPropio : null;
    }

    /// <summary>
    /// La primera hora desde ahora que cumple el margen, la separación, el límite del día y el horario de Madrid, y por qué
    /// espera (null si es ya). Cada día se mira por su hora de Madrid, así que los cambios de hora no lo descuadran.
    /// </summary>
    private static (DateTime Hora, string? Espera) PrimeraHora(ContextoAutomatico c)
    {
        var hora = c.AhoraUtc;
        string? espera = null;
        void Retrasar(DateTime a, string motivo)
        {
            if (a <= hora) return;
            hora = a;
            espera = motivo;
        }

        Retrasar(c.ListaDesde.AddMinutes(MinutosMargen), EsperaMargen);
        if (c.AutomaticosEnviados.Count > 0)
            Retrasar(c.AutomaticosEnviados.Max().AddMinutes(AjustesEnvio.MinutosEntreEnvios), EsperaSeparacion);

        var porDia = c.AutomaticosEnviados.GroupBy(f => Fechas.UtcAMadrid(f).Date).ToDictionary(g => g.Key, g => g.Count());
        // Termina: los días que vienen no tienen envíos, así que el límite deja de saltar.
        while (true)
        {
            var local = Fechas.UtcAMadrid(hora);
            if (porDia.GetValueOrDefault(local.Date) >= c.Ajustes.LimiteDiario)
                Retrasar(Apertura(local.Date.AddDays(1)), EsperaLimite);
            else if (local.Hour < AjustesEnvio.HoraDesde)
                Retrasar(Apertura(local.Date), EsperaHorario);
            else if (local.Hour >= AjustesEnvio.HoraHasta)
                Retrasar(Apertura(local.Date.AddDays(1)), EsperaHorario);
            else
                return (hora, espera);
        }
    }

    /// <summary>Las 9:00 de Madrid de <paramref name="dia"/>, en UTC (a esa hora nunca hay cambio de hora).</summary>
    private static DateTime Apertura(DateTime dia) => Fechas.MadridAUtc(dia.Date.AddHours(AjustesEnvio.HoraDesde));

    private static bool EsLaMisma(string direccion, string? otra) =>
        !string.IsNullOrWhiteSpace(otra) && string.Equals(direccion.Trim(), otra.Trim(), StringComparison.OrdinalIgnoreCase);
}
