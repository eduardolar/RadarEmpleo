using System.Globalization;

namespace RadarEmpleo.Domain;

/// <summary>
/// Cuándo se puede preparar el envío de una candidatura (F9) y qué avisar antes de mandarlo. Lógica pura, sin BD ni
/// reloj: el servicio le pasa lo que ha cargado y la hora en UTC.
/// </summary>
public static class ReglasEnvio
{
    /// <summary>Si a la misma empresa se le mandó otra candidatura hace menos de estos días, se avisa (no se bloquea).</summary>
    public const int DiasAvisoMismaEmpresa = 30;

    public const string MensajeActivo = "Esta candidatura ya tiene un correo preparado, enviándose o enviado.";
    public const string MensajeActivoPortal = "Esta candidatura ya tiene una solicitud por el portal pendiente o enviada.";
    public const string MensajeYaEnviada = "Esta candidatura ya está enviada.";
    public const string MensajeNoPreparada = "Solo se puede enviar una candidatura que está en «Preparada».";
    /// <summary>Al pulsar «Enviar correo», la candidatura ha salido de Preparada con el borrador abierto.</summary>
    public const string MensajeYaNoPreparada =
        "Esta candidatura ya no está como Preparada: el correo no se envía. Descártalo en la ficha.";
    public const string MensajePreparacionActiva = "Hay una preparación en marcha: espera a que termine para enviar.";
    public const string MensajeSinPreparacionLista = "Primero hace falta una preparación lista: el CV revisado es lo que se adjunta.";
    public const string MensajeBorradorSinEnviar = "Hay un correo sin enviar para esta candidatura: ábrelo en la ficha y envíalo o descártalo.";
    public const string MensajeCorreoSinConfirmar = "Antes, di en la ficha de la candidatura si el correo salió o no.";
    public const string MensajePortalYaEnviada = "La solicitud por el portal ya consta como enviada: no se puede deshacer.";
    public const string MensajePortalEnMarcha =
        "Hay una solicitud por el portal a medias para esta candidatura: termínala o descártala en la ficha.";

    /// <summary>
    /// Comprueba que se puede preparar un envío para <paramref name="candidatura"/> y devuelve la preparación de la que
    /// salen los adjuntos: la última que quedó Lista. Mira, por este orden: que no haya ya un envío que ocupa (el 409 lleva
    /// <c>envioActivoId</c> para que el front lo abra), que no esté enviada ya, que esté en Preparada, que no haya una
    /// preparación trabajando (con <c>preparacionActivaId</c>) y que haya alguna Lista.
    /// </summary>
    /// <param name="preparaciones">Las de la candidatura (las de otras se ignoran).</param>
    /// <param name="envios">Los de la candidatura (los de otras se ignoran).</param>
    /// <exception cref="ReglaNegocioException">Con su <see cref="CodigosEnvio"/>.</exception>
    public static Preparacion Comprobar(Candidatura candidatura, IEnumerable<Preparacion> preparaciones, IEnumerable<Envio> envios)
    {
        if (envios.Where(e => e.CandidaturaId == candidatura.Id && e.Ocupa).MaxBy(e => e.Id) is { } activo)
            throw new ReglaNegocioException(activo.Canal == CanalEnvio.Correo ? MensajeActivo : MensajeActivoPortal, CodigosEnvio.Activo)
            {
                Extensiones = new Dictionary<string, object?> { ["envioActivoId"] = activo.Id }
            };
        if (candidatura.Estado is EstadoCandidatura.Enviada or EstadoCandidatura.Entrevista or EstadoCandidatura.Oferta)
            throw new ReglaNegocioException(MensajeYaEnviada, CodigosEnvio.YaEnviada);
        if (candidatura.Estado != EstadoCandidatura.Preparada)
            throw new ReglaNegocioException(MensajeNoPreparada, CodigosEnvio.CandidaturaNoPreparada);

        var suyas = preparaciones.Where(p => p.CandidaturaId == candidatura.Id).ToList();
        if (suyas.Where(p => p.EsActiva).MaxBy(p => p.Id) is { } trabajando)
            throw new ReglaNegocioException(MensajePreparacionActiva, CodigosEnvio.PreparacionActiva)
            {
                Extensiones = new Dictionary<string, object?> { ["preparacionActivaId"] = trabajando.Id }
            };
        // La que entró en Lista la última es la que dejó los documentos vigentes (se publican al quedar Lista).
        return suyas.Where(p => p.Estado == EstadoPreparacion.Lista)
                   .OrderByDescending(p => p.FechaEstado).ThenByDescending(p => p.Id).FirstOrDefault()
               ?? throw new ReglaNegocioException(MensajeSinPreparacionLista, CodigosEnvio.SinPreparacionLista);
    }

    /// <summary>
    /// Un aviso si a la empresa de <paramref name="candidatura"/> ya se le envió otra candidatura hace menos de
    /// <see cref="DiasAvisoMismaEmpresa"/> días: «El 03/12/2026 ya enviaste una candidatura a Inditec («Backend .NET»)…».
    /// Cuenta las enviadas a mano (su <see cref="Candidatura.FechaEnvio"/>) y los correos de la app que salieron o quedaron
    /// sin confirmar. Null si no hay ninguna. Toma la más reciente.
    /// </summary>
    /// <param name="deLaEmpresa">Las candidaturas de la empresa (las de otras y la propia se ignoran).</param>
    /// <param name="envios">Los envíos de esas candidaturas (los de otras se ignoran).</param>
    public static string? AvisoMismaEmpresa(Candidatura candidatura, IEnumerable<Candidatura> deLaEmpresa,
        IEnumerable<Envio> envios, DateTime ahoraUtc)
    {
        if (UltimaAMismaEmpresa(candidatura, deLaEmpresa, envios, ahoraUtc) is not { } ultima) return null;

        var dia = Fechas.UtcAMadrid(ultima.Fecha).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var empresa = candidatura.Empresa?.Nombre ?? "esta empresa";
        return $"El {dia} ya enviaste una candidatura a {empresa} («{ultima.Candidatura.Puesto}»): mira que no sea la misma oferta.";
    }

    /// <summary>
    /// La otra candidatura enviada a la empresa de <paramref name="candidatura"/> hace menos de
    /// <see cref="DiasAvisoMismaEmpresa"/> días, y cuándo salió: la más reciente, contando lo mismo que
    /// <see cref="AvisoMismaEmpresa"/>. Null si no hay ninguna. En el envío automático (F11) no es un aviso: bloquea.
    /// </summary>
    public static (Candidatura Candidatura, DateTime Fecha)? UltimaAMismaEmpresa(Candidatura candidatura,
        IEnumerable<Candidatura> deLaEmpresa, IEnumerable<Envio> envios, DateTime ahoraUtc)
    {
        var otras = deLaEmpresa.Where(c => c.Id != candidatura.Id && c.EmpresaId == candidatura.EmpresaId)
            .ToDictionary(c => c.Id);
        var aMano = otras.Values.Where(c => c.FechaEnvio is not null).Select(c => (Candidatura: c, Fecha: c.FechaEnvio!.Value));
        var porCorreo = envios
            .Where(e => otras.ContainsKey(e.CandidaturaId) && e.Estado is EstadoEnvio.Enviada or EstadoEnvio.SinConfirmar)
            .Select(e => (Candidatura: otras[e.CandidaturaId], Fecha: e.FechaEnvio ?? e.ConfirmadoEn ?? e.FechaEstado));
        var desde = ahoraUtc.AddDays(-DiasAvisoMismaEmpresa);
        var ultima = aMano.Concat(porCorreo)
            .Where(x => x.Fecha > desde && x.Fecha <= ahoraUtc)
            .OrderByDescending(x => x.Fecha).FirstOrDefault();
        return ultima.Candidatura is null ? null : ultima;
    }

    /// <summary>
    /// Pasar la candidatura a Enviada a mano («Marcar enviada», «Mover a…», arrastrando en el tablero o al importar el registro)
    /// no se puede mientras su correo está a medias: con un borrador (<see cref="EstadoEnvio.EsperaTuOk"/>), porque se
    /// quedaría sin enviar, y enviándose o <see cref="EstadoEnvio.SinConfirmar"/>, porque antes hay que decir si salió (si
    /// salió, ya la pasa a Enviada el propio envío). Tampoco con el agente en el portal (<see cref="EstadosPortalAMedias"/>,
    /// F10c). Uno por portal en <see cref="EstadoEnvio.LoTerminasTu"/> no lo impide: lo envía Eduardo, así que el servicio
    /// lo cierra como Enviada (D7 de la F10). El envío no pasa por aquí. A cualquier otro estado, o sin nada a medias, no
    /// hace nada.
    /// </summary>
    /// <param name="estadosEnvios">Los estados de los envíos de la candidatura que se mueve.</param>
    /// <exception cref="ReglaNegocioException">Con <see cref="CodigosEnvio.CorreoEnMarcha"/> o <see cref="CodigosEnvio.PortalEnMarcha"/>.</exception>
    public static void ComprobarPasoAEnviada(EstadoCandidatura nuevo, IEnumerable<EstadoEnvio> estadosEnvios)
    {
        if (nuevo != EstadoCandidatura.Enviada) return;
        // TODO F10c (PR 9): ni esta regla ni MensajePortalEnMarcha distinguen el canal (LinkedIn, InfoJobs, web).
        var estados = estadosEnvios.ToList();
        if (estados.Any(EstadosPortalAMedias.Contains))
            throw new ReglaNegocioException(MensajePortalEnMarcha, CodigosEnvio.PortalEnMarcha);
        if (estados.Contains(EstadoEnvio.EsperaTuOk))
            throw new ReglaNegocioException(MensajeBorradorSinEnviar, CodigosEnvio.CorreoEnMarcha);
        if (estados.Any(e => e is EstadoEnvio.Enviando or EstadoEnvio.SinConfirmar))
            throw new ReglaNegocioException(MensajeCorreoSinConfirmar, CodigosEnvio.CorreoEnMarcha);
    }

    /// <summary>
    /// <see cref="ComprobarPasoAEnviada"/> y, si la candidatura pasa a Enviada a mano, cierra como Enviada («La enviaste tú
    /// por …») el envío por portal en <see cref="EstadoEnvio.LoTerminasTu"/> (D7 de la F10). Devuelve los cerrados.
    /// </summary>
    /// <param name="envios">Los de la candidatura que se mueve, seguidos por el contexto para guardarlos con ella.</param>
    /// <exception cref="ReglaNegocioException">Los de <see cref="ComprobarPasoAEnviada"/>: no cambia nada.</exception>
    public static IReadOnlyList<Envio> PasoAEnviada(EstadoCandidatura nuevo, IReadOnlyCollection<Envio> envios, DateTime ahoraUtc)
    {
        ComprobarPasoAEnviada(nuevo, envios.Select(e => e.Estado));
        if (nuevo != EstadoCandidatura.Enviada) return [];
        var cerrados = envios.Where(e => e.PuedeDecirQueLaEnviaste).ToList();
        foreach (var envio in cerrados) envio.YaLaHeEnviado(null, ahoraUtc);
        return cerrados;
    }

    /// <summary>
    /// Deshacer el paso a Enviada (<paramref name="deshecho"/>) no se puede si con él quedó enviada una solicitud por portal
    /// (por «Ya la he enviado» o por D7): está en Enviada con su <see cref="Envio.FechaEnvio"/> igual o posterior al cambio, y
    /// volver atrás la dejaría Enviada para siempre con la candidatura sin enviar. A cualquier otro estado, nada.
    /// </summary>
    /// <exception cref="ReglaNegocioException"><see cref="CodigosEnvio.YaEnviada"/>.</exception>
    public static void ComprobarDeshacer(CambioEstado deshecho, IEnumerable<Envio> envios)
    {
        if (deshecho.A != EstadoCandidatura.Enviada) return;
        if (envios.Any(e => e.Canal != CanalEnvio.Correo && e.Estado == EstadoEnvio.Enviada && e.FechaEnvio >= deshecho.Fecha))
            throw new ReglaNegocioException(MensajePortalYaEnviada, CodigosEnvio.YaEnviada);
    }

    /// <summary>Los estados de un correo a medias, los que impiden pasar a Enviada a mano (<see cref="ComprobarPasoAEnviada"/>).</summary>
    public static readonly IReadOnlyList<EstadoEnvio> EstadosCorreoAMedias =
        [EstadoEnvio.EsperaTuOk, EstadoEnvio.Enviando, EstadoEnvio.SinConfirmar];

    /// <summary>
    /// Los de un envío por portal con el agente trabajando o esperando a Eduardo (F10c): también impiden pasar a Enviada a
    /// mano (<see cref="ComprobarPasoAEnviada"/>). <see cref="EstadoEnvio.LoTerminasTu"/> no está: ese lo cierra el servicio.
    /// </summary>
    public static readonly IReadOnlyList<EstadoEnvio> EstadosPortalAMedias =
        [EstadoEnvio.Comprobando, EstadoEnvio.Rellenando, EstadoEnvio.NecesitaTuAyuda];

    /// <summary>
    /// El canal de la preparación: su <see cref="Preparacion.CanalPrevisto"/> si es uno válido y, si no, el correo (el
    /// flujo de la F9). No mira el enlace: una oferta de LinkedIn puede pedir el CV por correo.
    /// </summary>
    public static CanalEnvio CanalDe(Preparacion preparacion) =>
        preparacion.CanalPrevisto is { } previsto && Enum.IsDefined(previsto) ? previsto : CanalEnvio.Correo;

    /// <summary>
    /// Solo una propuesta para el PR 2 de la F10 (qué opción ofrecer primero): Eduardo siempre puede elegir correo.
    /// LinkedIn o InfoJobs si el enlace de la oferta es suyo (también sus subdominios, como <c>es.linkedin.com</c>), la
    /// web de la empresa si es de un sistema de selección conocido (<see cref="SistemasSeleccion.Detectar"/>) y, si no, el
    /// correo.
    /// </summary>
    public static CanalEnvio CanalSugerido(Candidatura candidatura)
    {
        var host = Uri.TryCreate(Enlaces.ConHttps(candidatura.Enlace), UriKind.Absolute, out var url) ? url.IdnHost : "";
        if (EsDe(host, "linkedin.com")) return CanalEnvio.LinkedIn;
        if (EsDe(host, "infojobs.net")) return CanalEnvio.InfoJobs;
        return SistemasSeleccion.Detectar(candidatura.Enlace) is not null ? CanalEnvio.WebEmpresa : CanalEnvio.Correo;
    }

    private static bool EsDe(string host, string dominio) =>
        host.Equals(dominio, StringComparison.OrdinalIgnoreCase)
        || host.EndsWith("." + dominio, StringComparison.OrdinalIgnoreCase);
}
