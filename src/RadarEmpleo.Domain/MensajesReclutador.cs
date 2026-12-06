namespace RadarEmpleo.Domain;

/// <summary>
/// Qué borrador de mensaje para LinkedIn se pide desde la ficha (F16b, apartado 3.5 del plan). Cuál se puede pedir depende
/// del estado de la candidatura.
/// </summary>
public enum TipoMensajeReclutador
{
    /// <summary>Presentarse a quien publica la oferta (Detectada, Preparada o Enviada).</summary>
    Presentarse,
    /// <summary>Preguntar cómo va tras enviar la candidatura (Enviada).</summary>
    Seguimiento,
    /// <summary>Dar las gracias tras la entrevista (Entrevista u Oferta).</summary>
    Agradecer
}

/// <summary>Los largos del borrador y de lo que Eduardo añade al pedirlo (F16b).</summary>
public static class LimitesMensajeReclutador
{
    /// <summary>La nota de la invitación de conexión y el mensaje.</summary>
    public const int LargoNota = 200, LargoMensaje = 1_200;

    /// <summary>Las frases de los datos en que se apoya el borrador.</summary>
    public const int MaximoApoyos = 3, LargoApoyo = 200;

    /// <summary>El nombre de quien lo recibe (opcional, lo escribe Eduardo) y «algo que quieras mencionar».</summary>
    public const int LargoNombre = 60, LargoComentario = 300;
}
