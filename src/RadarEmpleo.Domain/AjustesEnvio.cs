namespace RadarEmpleo.Domain;

/// <summary>
/// Los ajustes del envío automático por correo (F11): una sola fila (<see cref="IdUnico"/>). Nace apagado. Lo cambian solo
/// sus métodos, y cada cambio sube <see cref="Version"/> (el token de concurrencia). El horario y la separación entre envíos
/// son fijos (D10 de la F11): solo el <see cref="LimiteDiario"/> se puede cambiar. Sin BD ni reloj: la hora llega de fuera,
/// en UTC.
/// </summary>
public class AjustesEnvio
{
    public const int IdUnico = 1;
    public const int LimiteDiarioPorDefecto = 3, LimiteMinimo = 1, LimiteMaximo = 5;
    /// <summary>Minutos que tienen que pasar entre dos envíos automáticos.</summary>
    public const int MinutosEntreEnvios = 10;
    /// <summary>Solo se envía de <see cref="HoraDesde"/>:00 a <see cref="HoraHasta"/>:00 de Madrid (las 21:00 ya no).</summary>
    public const int HoraDesde = 9, HoraHasta = 21;
    /// <summary>Rechazos seguidos de Outlook que pausan el automático (D7 de la F11).</summary>
    public const int FallosParaPausar = 2;
    public const int LargoMotivoPausa = 500;
    public const string CampoLimiteDiario = "limiteDiario";

    public const string MensajeLimiteFuera = "El límite diario tiene que estar entre 1 y 5 envíos.";
    public const string MotivoPausaManual = "Lo has pausado tú.";
    public const string MotivoPausaRechazos = "Outlook ha rechazado dos envíos seguidos.";
    public const string MotivoPausaSinConfirmar = "No se sabe si salió el último envío: dilo en su ficha.";
    public const string MotivoPausaCorreo = "Hay que volver a conectar el correo.";
    public const string MotivoPausaGasto = "Se ha llegado al tope de gasto de hoy.";

    public int Id { get; private set; } = IdUnico;
    /// <summary>Lo ha activado Eduardo (el segundo interruptor: el primero es <c>Envio:AutomaticoPermitido</c>).</summary>
    public bool Activo { get; private set; }
    /// <summary>Cuándo se activó por última vez (null apagado).</summary>
    public DateTime? ActivadoEn { get; private set; }
    /// <summary>
    /// Desde la última activación ya ha salido un envío confirmado por Eduardo (el «ensayo», D1 de la F11). Mientras no,
    /// el siguiente espera su OK.
    /// </summary>
    public bool PrimeroConfirmado { get; private set; }
    /// <summary>Envíos automáticos como mucho por día de Madrid (<see cref="LimiteMinimo"/>-<see cref="LimiteMaximo"/>).</summary>
    public int LimiteDiario { get; private set; } = LimiteDiarioPorDefecto;
    public bool Pausado { get; private set; }
    /// <summary>Por qué está en pausa, para Eduardo. Null sin pausa.</summary>
    public string? MotivoPausa { get; private set; }
    public DateTime? PausadoEn { get; private set; }
    /// <summary>Rechazos seguidos de Outlook desde el último que salió.</summary>
    public int FallosSeguidos { get; private set; }
    /// <summary>Sube con cada cambio: el token de concurrencia de la fila.</summary>
    public int Version { get; private set; }

    /// <summary>Activo y sin pausa: puede salir algo solo.</summary>
    public bool EnMarcha => Activo && !Pausado;

    /// <summary>
    /// Lo enciende: el primero que se prepare esperará el OK de Eduardo, y se quitan la pausa y los fallos. Si ya estaba
    /// activo no cambia nada (no es una activación nueva).
    /// </summary>
    public void Activar(DateTime ahoraUtc)
    {
        if (Activo) return;
        Activo = true;
        ActivadoEn = ahoraUtc;
        PrimeroConfirmado = false;
        QuitarPausa();
        Version++;
    }

    /// <summary>Lo apaga, con la pausa y los fallos. Si ya estaba apagado no cambia nada.</summary>
    public void Desactivar()
    {
        if (!Activo) return;
        Activo = false;
        ActivadoEn = null;
        PrimeroConfirmado = false;
        QuitarPausa();
        Version++;
    }

    /// <summary>
    /// Lo pausa con su <paramref name="motivo"/> (recortado a <see cref="LargoMotivoPausa"/>). Si ya estaba en pausa se
    /// queda el primer motivo (es lo que hay que arreglar antes), y apagado no hay nada que pausar.
    /// </summary>
    /// <returns>Si ha pasado a pausa ahora (para avisar a Eduardo una sola vez).</returns>
    /// <exception cref="ArgumentException">Sin motivo (lo pone el código).</exception>
    public bool Pausar(string motivo, DateTime ahoraUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(motivo);
        if (!Activo || Pausado) return false;
        Pausado = true;
        MotivoPausa = Textos.Recortar(motivo.Trim(), LargoMotivoPausa);
        PausadoEn = ahoraUtc;
        Version++;
        return true;
    }

    /// <summary>Quita la pausa y los fallos seguidos. Sin pausa no cambia nada.</summary>
    /// <returns>Si estaba en pausa.</returns>
    public bool Reanudar()
    {
        if (!Pausado) return false;
        QuitarPausa();
        Version++;
        return true;
    }

    /// <summary>Outlook ha rechazado un envío automático: a los <see cref="FallosParaPausar"/> seguidos, pausa.</summary>
    /// <returns>Si con este ha pasado a pausa.</returns>
    public bool AnotarFallo(DateTime ahoraUtc)
    {
        FallosSeguidos++;
        Version++;
        return FallosSeguidos >= FallosParaPausar && Pausar(MotivoPausaRechazos, ahoraUtc);
    }

    /// <summary>Ha salido un envío automático: los fallos seguidos vuelven a cero.</summary>
    public void AnotarExito()
    {
        if (FallosSeguidos == 0) return;
        FallosSeguidos = 0;
        Version++;
    }

    /// <summary>Eduardo ha enviado el «ensayo» de esta activación: los siguientes ya pueden salir solos. Apagado, nada.</summary>
    public void ConfirmarPrimero()
    {
        if (!Activo || PrimeroConfirmado) return;
        PrimeroConfirmado = true;
        Version++;
    }

    /// <summary>Cambia el límite de envíos automáticos por día.</summary>
    /// <exception cref="ValidacionException">Fuera de <see cref="LimiteMinimo"/>-<see cref="LimiteMaximo"/> (campo
    /// <see cref="CampoLimiteDiario"/>): no cambia nada.</exception>
    public void CambiarLimite(int limiteDiario)
    {
        if (limiteDiario is < LimiteMinimo or > LimiteMaximo)
            throw new ValidacionException(MensajeLimiteFuera, CampoLimiteDiario);
        if (LimiteDiario == limiteDiario) return;
        LimiteDiario = limiteDiario;
        Version++;
    }

    private void QuitarPausa()
    {
        Pausado = false;
        MotivoPausa = null;
        PausadoEn = null;
        FallosSeguidos = 0;
    }
}
