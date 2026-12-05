using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Lleva una <see cref="Preparacion"/> (F8) por sus pasos sobre la cola de ejecuciones: cada paso es una
/// <see cref="EjecucionAgente"/> con su <see cref="EjecucionAgente.PreparacionId"/> y su <see cref="EjecucionAgente.Paso"/>.
/// <list type="bullet">
/// <item>Empezar, reintentar, volver a revisar y cancelar (lo que pide Eduardo) pasan por aquí, dentro del cerrojo de la cola.</item>
/// <item>Al empezar la ejecución del paso 1, la preparación pasa de EnCola a Redactando (<see cref="AlEmpezarAsync"/>).</item>
/// <item>
/// Al cerrarse una ejecución (<see cref="AlCerrarAsync"/>): su coste se suma a la preparación; si terminó bien y trae
/// <see cref="ResultadoTarea.Siguiente"/>, se encola ese paso; si no, y la preparación sigue activa sin otra ejecución
/// viva, queda en Error con el mensaje de la ejecución (o Cancelada, si se canceló la ejecución). El cambio de la
/// ejecución, el de la preparación y la ejecución nueva van en el mismo <c>SaveChanges</c>: o se guarda todo o nada.
/// </item>
/// <item>
/// La regla que lo sostiene: una preparación activa siempre tiene una ejecución en cola o en curso. Si la API se cae en el
/// único hueco que queda (el manejador ya ha guardado el nuevo estado de la preparación y la ejecución sigue en curso), al
/// arrancar <see cref="RecuperarAsync"/> deja en Error toda preparación activa (ninguna ejecución sigue viva tras un
/// reinicio), con <see cref="Preparacion.MensajeInterrumpida"/> y el estado en el que iba: «Reintentar» repite ese paso.
/// </item>
/// </list>
/// Para los manejadores de los pasos (D2, D3): cambian y guardan la preparación en su propio contexto, fuera del cerrojo.
/// Si ese guardado lanza <see cref="DbUpdateConcurrencyException"/> es que «Cancelar» (u otro cambio) la ha guardado entre
/// medias (tokens de concurrencia Estado y Paso): hay que capturarla y no devolver <see cref="ResultadoTarea.Siguiente"/>;
/// la preparación ya está como debe y <see cref="AlCerrarAsync"/> solo le sumará el coste.
/// El tope de uso de la preparación (<see cref="OpcionesEjecutor.TopePreparacionUsd"/>) se mira cada vez que se encola un
/// paso (<see cref="ColaEjecuciones.NuevaDePreparacionAsync"/>): si no cabe, Error con
/// <see cref="MensajesEjecucion.TopePreparacion"/>.
/// </summary>
public sealed class OrquestadorPreparacion(IDbContextFactory<AppDbContext> factory, IClock reloj, ColaEjecuciones cola)
{
    /// <summary>Veces que se repite cancelar si otro guardado ha cambiado la preparación entre medias.</summary>
    private const int Intentos = 3;

    /// <summary>Al cancelar, la preparación ha cambiado entre medias todas las veces que se ha intentado.</summary>
    public const string MensajeCambiada = "La preparación acaba de cambiar; vuelve a intentarlo.";

    /// <summary>Se pide reintentar una preparación que ya tiene un paso en cola o en marcha.</summary>
    public const string MensajePasoEnMarcha = "Esta preparación ya tiene un paso en marcha: espera a que termine.";

    /// <summary>
    /// Lanza una preparación recién creada (EnCola): encola su paso 1 (Redactar). Pedirlo dos veces no encola otra: la
    /// segunda devuelve <c>Nueva = false</c> (doble clic). Devuelve la preparación como queda, o null si no existe.
    /// </summary>
    /// <exception cref="ReglaNegocioException">Ya ha empezado o terminado, o no se puede encolar (ver <see cref="ColaEjecuciones.EncolarAsync(int, int, CancellationToken)"/>).</exception>
    public async Task<(Preparacion Preparacion, bool Nueva)?> EmpezarAsync(int preparacionId, CancellationToken cancelacion = default) =>
        await cola.EncolarAsync(preparacionId, 1, cancelacion) is { } encolada
            ? (await LeerAsync(preparacionId, cancelacion), encolada.Nueva)
            : null;

    /// <summary>
    /// Desde Error repite el paso en el que falló; desde ConFallos pide una corrección más (<see cref="Preparacion.Reintentar"/>).
    /// El cambio de estado y la ejecución nueva se guardan juntos: si no se puede encolar (tope…), la preparación no cambia.
    /// Devuelve la preparación como queda, o null si no existe.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No está en Error ni en ConFallos, ya tiene un paso en marcha
    /// (<see cref="MensajePasoEnMarcha"/>; no debería pasar: en reposo no tiene ninguno) o no se puede encolar.</exception>
    public Task<Preparacion?> ReintentarAsync(int preparacionId, CancellationToken cancelacion = default) =>
        EncolarDesdeReposoAsync(preparacionId, p => p.Reintentar(reloj.AhoraUtc), cancelacion);

    /// <summary>
    /// Desde Lista o ConFallos (con fallos del revisor), revisa otra vez los documentos de la vuelta actual
    /// (<see cref="Preparacion.VolverARevisar"/>): encola solo Revisar. Como al reintentar, el cambio de estado y la ejecución
    /// nueva se guardan juntos y el tope de la preparación vale igual (no se lo salta): si no cabe, la preparación no cambia.
    /// Devuelve la preparación como queda, o null si no existe.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No se puede volver a revisar (<see cref="CodigosPreparacion.NoRevisable"/>) o
    /// no se puede encolar.</exception>
    public Task<Preparacion?> VolverARevisarAsync(int preparacionId, CancellationToken cancelacion = default) =>
        EncolarDesdeReposoAsync(preparacionId, p => p.VolverARevisar(reloj.AhoraUtc), cancelacion);

    /// <summary>Aplica <paramref name="cambio"/> a una preparación en reposo y encola su paso, todo en el mismo guardado.</summary>
    private async Task<Preparacion?> EncolarDesdeReposoAsync(int preparacionId, Action<Preparacion> cambio, CancellationToken cancelacion)
    {
        var encolada = await cola.EncolarPreparacionAsync(preparacionId, cambio, cancelacion);
        if (encolada is null) return null;
        // Con una ejecución viva no se ha guardado nada: no se reintenta en silencio.
        if (!encolada.Value.Nueva) throw new ReglaNegocioException(MensajePasoEnMarcha, CodigosPreparacion.Cambiada);
        return await LeerAsync(preparacionId, cancelacion);
    }

    /// <summary>
    /// Deja la preparación Cancelada y cancela su ejecución: si estaba en cola, al momento; si estaba en curso, se corta
    /// (su coste se sumará cuando muera). Devuelve la preparación como queda, o null si no existe.
    /// </summary>
    /// <exception cref="ReglaNegocioException">Ya ha terminado, o ha cambiado entre medias cada vez (<see cref="MensajeCambiada"/>).</exception>
    public async Task<Preparacion?> CancelarAsync(int preparacionId, CancellationToken cancelacion = default)
    {
        await cola.Cerrojo.WaitAsync(cancelacion);
        try
        {
            for (var intento = 1; ; intento++)
            {
                await using var db = await factory.CreateDbContextAsync(cancelacion);
                var preparacion = await db.Preparaciones.FirstOrDefaultAsync(p => p.Id == preparacionId, cancelacion);
                if (preparacion is null) return null;
                preparacion.Cancelar(reloj.AhoraUtc);
                var vivas = await db.EjecucionesAgente
                    .Where(e => e.PreparacionId == preparacionId && (e.Estado == EstadoEjecucion.EnCola || e.Estado == EstadoEjecucion.EnCurso))
                    .ToListAsync(cancelacion);
                foreach (var ejecucion in vivas.Where(e => !e.CancelacionPedida))
                    await cola.PedirCancelacionAsync(db, ejecucion, cancelacion);
                try
                {
                    await db.SaveChangesAsync(cancelacion);
                }
                catch (DbUpdateConcurrencyException) when (intento < Intentos)
                {
                    // El manejador de un paso ha guardado la preparación justo ahora: se vuelve a leer y a cancelar.
                    continue;
                }
                catch (DbUpdateConcurrencyException)
                {
                    throw new ReglaNegocioException(MensajeCambiada, CodigosPreparacion.Cambiada);
                }
                foreach (var ejecucion in vivas) await cola.CortarAsync(ejecucion);
                return preparacion;
            }
        }
        finally
        {
            cola.Cerrojo.Release();
        }
    }

    /// <summary>
    /// La ejecución de un paso empieza (sin guardar, en el contexto del procesador): la del paso 1 lleva la preparación de
    /// EnCola a Redactando.
    /// </summary>
    internal static async Task AlEmpezarAsync(AppDbContext db, EjecucionAgente ejecucion, DateTime ahoraUtc, CancellationToken cancelacion)
    {
        if (ejecucion.PreparacionId is not { } id) return;
        var preparacion = await db.Preparaciones.FirstOrDefaultAsync(p => p.Id == id, cancelacion);
        if (preparacion?.Estado == EstadoPreparacion.EnCola && preparacion.EjecucionPendiente?.Paso == ejecucion.Paso)
            preparacion.EmpezarRedaccion(ahoraUtc);
    }

    /// <summary>
    /// Una ejecución acaba de quedar terminada en <paramref name="db"/> (sin guardar): suma su coste a su preparación y,
    /// si la preparación sigue activa y no tiene otra ejecución viva, encola <paramref name="siguiente"/> (si terminó bien y
    /// es el paso que tiene pendiente) o la deja en Error o Cancelada (también si terminó bien pero se había pedido
    /// cancelarla: no se encadena nada). Dentro del cerrojo de la cola.
    /// </summary>
    /// <returns>La ejecución nueva que hay que avisar después de guardar, o null.</returns>
    /// <param name="log">Donde se explica por qué queda en Error con <see cref="MensajesEjecucion.Inesperado"/> (un fallo de
    /// código del manejador: un siguiente paso viejo o ninguno con la preparación activa).</param>
    internal static async Task<EjecucionAgente?> AlCerrarAsync(AppDbContext db, EjecucionAgente cerrada, PasoPreparacion? siguiente,
        ColaEjecuciones cola, ILogger log, DateTime ahoraUtc, CancellationToken cancelacion)
    {
        if (cerrada.PreparacionId is not { } id) return null;
        var preparacion = await db.Preparaciones.FirstOrDefaultAsync(p => p.Id == id, cancelacion);
        if (preparacion is null) return null;
        preparacion.SumarCoste(ReglasGasto.GastoComputable(cerrada));
        if (!preparacion.EsActiva) return null;
        // Otra ejecución suya está en marcha (en la BD, esta sigue en curso hasta que se guarde): esa la lleva.
        if (await db.EjecucionesAgente.AnyAsync(e => e.PreparacionId == id && e.Id != cerrada.Id
                && (e.Estado == EstadoEjecucion.EnCola || e.Estado == EstadoEjecucion.EnCurso), cancelacion))
            return null;

        // Eduardo pidió cancelarla (desde la lista de ejecuciones) cuando Claude ya había respondido: la ejecución termina
        // con lo hecho, pero la preparación no sigue.
        if (cerrada.Estado == EstadoEjecucion.Cancelada || cerrada.CancelacionPedida)
        {
            preparacion.Cancelar(ahoraUtc);
            return null;
        }
        if (cerrada.Estado == EstadoEjecucion.Ok && siguiente is { } paso && paso.PreparacionId == id
            && preparacion.EjecucionPendiente?.Paso == paso.Paso)
        {
            try
            {
                return await cola.NuevaDePreparacionAsync(db, preparacion, ahoraUtc, comprobarTopeDiario: false, cerrada.Id, cancelacion);
            }
            catch (ReglaNegocioException error)
            {
                preparacion.Fallar(ahoraUtc, error.Message);
                return null;
            }
        }
        // Sin siguiente paso y todavía activa: nadie la va a seguir llevando.
        if (cerrada.Estado == EstadoEjecucion.Ok)
            log.LogError("La ejecución {Id} (paso {Paso}) de la preparación {Preparacion} terminó bien {Motivo}, con la preparación " +
                "en {Estado} (paso {PasoPreparacion}): queda en Error.", cerrada.Id, cerrada.Paso, id,
                siguiente is null ? "sin siguiente paso" : $"con un siguiente paso que no es el pendiente ({siguiente.PreparacionId}, {siguiente.Paso})",
                preparacion.Estado, preparacion.Paso);
        preparacion.Fallar(ahoraUtc, cerrada.Error ?? MensajesEjecucion.Inesperado);
        return null;
    }

    /// <summary>
    /// El último recurso del procesador cuando cerrar <paramref name="cerrada"/> (ya guardada como terminada) choca una y
    /// otra vez con su preparación: lo que haría <see cref="AlCerrarAsync"/>, pero con UPDATE directos, sin tokens de
    /// concurrencia y sin encadenar nada. Suma su coste a la preparación y, si sigue activa y sin otra ejecución viva, la
    /// deja Cancelada (si se canceló la ejecución) o en Error con el mensaje de la ejecución o
    /// <see cref="MensajesEjecucion.Inesperado"/>, recordando el estado en el que falló (como
    /// <see cref="Preparacion.Fallar"/> y <see cref="Preparacion.Cancelar"/>). Si estaba revisando otra vez, como ellos, la
    /// devuelve al estado de antes con el aviso (<see cref="Preparacion.EstadoAntesDeRevisar"/>). Devuelve si la ha dejado en reposo.
    /// </summary>
    internal static async Task<bool> CerrarSinTokensAsync(AppDbContext db, EjecucionAgente cerrada, DateTime ahoraUtc,
        CancellationToken cancelacion)
    {
        if (cerrada.PreparacionId is not { } id) return false;
        var suya = db.Preparaciones.Where(p => p.Id == id);
        var gasto = ReglasGasto.GastoComputable(cerrada);
        if (gasto > 0) await suya.ExecuteUpdateAsync(s => s.SetProperty(p => p.CosteUsd, p => p.CosteUsd + gasto), cancelacion);

        var activa = suya.Where(p => Preparacion.EstadosActivos.Contains(p.Estado) && !db.EjecucionesAgente.Any(e => e.PreparacionId == id
            && e.Id != cerrada.Id && (e.Estado == EstadoEjecucion.EnCola || e.Estado == EstadoEjecucion.EnCurso)));
        var cancelada = cerrada.Estado == EstadoEjecucion.Cancelada || cerrada.CancelacionPedida;
        var error = Textos.Recortar(cerrada.Error ?? MensajesEjecucion.Inesperado, Preparacion.LargoError);
        // Revisando otra vez: vuelve a como estaba, con el aviso (en un UPDATE, «Estado = EstadoAntesDeRevisar» toma el de antes).
        var aviso = cancelada ? Preparacion.MensajeRevisionCancelada : error;
        if (await activa.Where(p => p.EstadoAntesDeRevisar != null).ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Estado, p => p.EstadoAntesDeRevisar!.Value)
                .SetProperty(p => p.EstadoAntesDeRevisar, (EstadoPreparacion?)null)
                .SetProperty(p => p.AvisoRevision, aviso)
                .SetProperty(p => p.FechaEstado, ahoraUtc)
                .SetProperty(p => p.Fin, ahoraUtc), cancelacion) > 0)
            return true;
        activa = activa.Where(p => p.EstadoAntesDeRevisar == null);
        if (cancelada)
            return await activa.ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Estado, EstadoPreparacion.Cancelada)
                .SetProperty(p => p.FechaEstado, ahoraUtc)
                .SetProperty(p => p.Fin, ahoraUtc), cancelacion) > 0;
        // En un UPDATE, «EstadoAlFallar = Estado» toma el estado de antes del cambio.
        return await activa.ExecuteUpdateAsync(s => s
            .SetProperty(p => p.EstadoAlFallar, p => (EstadoPreparacion?)p.Estado)
            .SetProperty(p => p.Estado, EstadoPreparacion.Error)
            .SetProperty(p => p.Error, error)
            .SetProperty(p => p.FechaEstado, ahoraUtc)
            .SetProperty(p => p.Fin, ahoraUtc), cancelacion) > 0;
    }

    /// <summary>
    /// Al arrancar la API, en el mismo contexto en el que el procesador acaba de cerrar <paramref name="interrumpidas"/> (sin
    /// guardar): suma su coste a sus preparaciones y deja en Error, con <see cref="Preparacion.MensajeInterrumpida"/>, todas
    /// las preparaciones activas (tras un reinicio ninguna tiene ya una ejecución viva). Devuelve cuántas.
    /// </summary>
    internal static async Task<int> RecuperarAsync(AppDbContext db, IEnumerable<EjecucionAgente> interrumpidas, DateTime ahoraUtc,
        CancellationToken cancelacion)
    {
        foreach (var ejecucion in interrumpidas)
            if (ejecucion.PreparacionId is { } id && await db.Preparaciones.FindAsync([id], cancelacion) is { } suya)
                suya.SumarCoste(ReglasGasto.GastoComputable(ejecucion));
        var activas = await db.Preparaciones.Where(p => Preparacion.EstadosActivos.Contains(p.Estado)).ToListAsync(cancelacion);
        foreach (var preparacion in activas) preparacion.Fallar(ahoraUtc, Preparacion.MensajeInterrumpida);
        return activas.Count;
    }

    private async Task<Preparacion> LeerAsync(int id, CancellationToken cancelacion)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        return await db.Preparaciones.AsNoTracking().SingleAsync(p => p.Id == id, cancelacion);
    }
}
