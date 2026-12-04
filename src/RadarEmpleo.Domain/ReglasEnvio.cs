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
    public const string MensajeYaEnviada = "Esta candidatura ya está enviada.";
    public const string MensajeNoPreparada = "Solo se puede enviar una candidatura que está en «Preparada».";
    public const string MensajePreparacionActiva = "Hay una preparación en marcha: espera a que termine para enviar.";
    public const string MensajeSinPreparacionLista = "Primero hace falta una preparación lista: el CV revisado es lo que se adjunta.";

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
            throw new ReglaNegocioException(MensajeActivo, CodigosEnvio.Activo)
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
    /// Un aviso si a la empresa de <paramref name="candidatura"/> ya se le mandó (o quedó sin confirmar) un correo de otra
    /// candidatura hace menos de <see cref="DiasAvisoMismaEmpresa"/> días: «El 03/12/2026 ya mandaste un correo a Inditec
    /// por «Backend .NET»…». Null si no hay ninguno. Toma el más reciente.
    /// </summary>
    /// <param name="envios">Envíos con su <see cref="Envio.Candidatura"/> cargada (para la empresa y el puesto).</param>
    public static string? AvisoMismaEmpresa(Candidatura candidatura, IEnumerable<Envio> envios, DateTime ahoraUtc)
    {
        var desde = ahoraUtc.AddDays(-DiasAvisoMismaEmpresa);
        var ultimo = envios
            .Where(e => e.CandidaturaId != candidatura.Id && e.Candidatura.EmpresaId == candidatura.EmpresaId
                        && e.Estado is EstadoEnvio.Enviada or EstadoEnvio.SinConfirmar)
            .Select(e => (Envio: e, Fecha: e.FechaEnvio ?? e.ConfirmadoEn ?? e.FechaEstado))
            .Where(x => x.Fecha > desde && x.Fecha <= ahoraUtc)
            .OrderByDescending(x => x.Fecha).FirstOrDefault();
        if (ultimo.Envio is null) return null;

        var dia = Fechas.UtcAMadrid(ultimo.Fecha).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var empresa = candidatura.Empresa?.Nombre ?? "esta empresa";
        return $"El {dia} ya mandaste un correo a {empresa} por «{ultimo.Envio.Candidatura.Puesto}»: mira que no sea la misma oferta.";
    }
}
