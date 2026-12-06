using System.Diagnostics;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Lanza las ejecuciones de una en una y por orden (la más antigua en cola primero). Para cada una: vuelve a mirar el
/// tope, coge el bloqueo compartido (o espera, como mucho una hora), calcula los hashes del registro y del perfil,
/// lanza Claude (o no, si el manejador la termina sin él), vuelve a calcular los hashes y deja la ejecución en Ok, Error
/// o Cancelada. Si la tarea puede escribir (el Rastreo), saca antes y después una <see cref="FotoCurriculum"/>: si ha
/// cambiado algo que no le tocaba, queda en Error y su resultado no se aplica. Una tarea por partes lanza una consulta
/// por parte, en serie, dentro de la misma ejecución: se para al cancelarla, al parar la API o si no encuentra Claude; con cualquier otro fallo sigue con la siguiente. Si no sale
/// ninguna, Error con el mensaje de la primera; si sale alguna, el manejador decide con todas
/// (<see cref="IManejadorTarea.AplicarPartesAsync"/>). El coste y los turnos son la suma. Al arrancar, nada de lo que se
/// quedó a medias se relanza solo (<see cref="RecuperarAsync"/>). Si otra
/// API ya procesa la cola de la misma base de datos (<see cref="ExclusionBaseDatos"/>), esta no recupera, no mata ni
/// lanza nada: lo avisa en el log y lo vuelve a intentar en cada sondeo.
/// </summary>
public sealed class ProcesadorEjecuciones : BackgroundService
{
    private const string ClaveLog = "ejecucion-";

    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly IClock _reloj;
    private readonly RutasCurriculum _rutas;
    private readonly OpcionesEjecutor _opciones;
    private readonly ColaEjecuciones _cola;
    private readonly BloqueoCompartido _bloqueo;
    private readonly IEjecutorClaude _ejecutor;
    private readonly ILectorCurriculum _lector;
    private readonly IServiceScopeFactory _ambitos;
    private readonly ILogger<ProcesadorEjecuciones> _log;
    private readonly GuardiaCola _guardia;
    private readonly EscriturasDeLaApp _escrituras;
    private bool _avisadoSinExclusion;
    private bool _recuperado;

    public ProcesadorEjecuciones(IDbContextFactory<AppDbContext> factory, IClock reloj, RutasCurriculum rutas, OpcionesEjecutor opciones,
        ColaEjecuciones cola, BloqueoCompartido bloqueo, IEjecutorClaude ejecutor, ILectorCurriculum lector, IServiceScopeFactory ambitos,
        GuardiaCola guardia, ILogger<ProcesadorEjecuciones> log, EscriturasDeLaApp? escrituras = null)
    {
        _escrituras = escrituras ?? new EscriturasDeLaApp();
        _guardia = guardia;
        _factory = factory;
        _reloj = reloj;
        _rutas = rutas;
        _opciones = opciones;
        _cola = cola;
        _bloqueo = bloqueo;
        _ejecutor = ejecutor;
        _lector = lector;
        _ambitos = ambitos;
        _log = log;
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        _recuperado = await RecuperarAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Sin la exclusión, otra API lleva la cola; si esa se cierra, esta la coge (y recupera) en el siguiente sondeo.
                if (!_recuperado && (_recuperado = await RecuperarAsync(stoppingToken)))
                    _log.LogInformation("Esta API pasa a llevar la cola de agentes.");
                while (await ProcesarSiguienteAsync(stoppingToken)) { }
                await _cola.EsperarAvisoAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                // La BD no responde o similar: se vuelve a intentar en el siguiente sondeo.
                _log.LogError("Fallo en la cola de agentes: {Detalle}", DatosEnLog.Detalle(error));
                await Task.Delay(_opciones.IntervaloSondeo, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
            }
        }
    }

    /// <summary>
    /// Al arrancar la API: lo que estaba en curso queda en Error («Se cortó porque la app se cerró…») y lo que estaba en cola, Cancelada;
    /// las preparaciones de CV y carta que estaban trabajando quedan en Error (<see cref="OrquestadorPreparacion.RecuperarAsync"/>);
    /// si sigue vivo el claude.exe de una ejecución (mismo pid, hora de inicio y nombre), se mata con su árbol; se borra
    /// el bloqueo propio caducado, los logs y carpetas de ejecución de más de 60 días y las carpetas de las preparaciones que
    /// llevan más de 60 días en reposo (<see cref="LimpiarPreparacionesAsync"/>). Solo si esta API tiene la
    /// exclusión de la base de datos; si no, no toca nada y devuelve false.
    /// </summary>
    public async Task<bool> RecuperarAsync(CancellationToken cancelacion = default)
    {
        if (!_guardia.Intentar())
        {
            if (!_avisadoSinExclusion) _log.LogWarning("Esta API no lleva la cola de agentes: {Motivo}", _guardia.Motivo);
            _avisadoSinExclusion = true;
            return false;
        }
        var ahora = _reloj.AhoraUtc;
        List<FotoPreparacion> fotoPreparaciones;
        await using (var db = await _factory.CreateDbContextAsync(cancelacion))
        {
            var pendientes = await db.EjecucionesAgente
                .Where(e => e.Estado == EstadoEjecucion.EnCola || e.Estado == EstadoEjecucion.EnCurso)
                .ToListAsync(cancelacion);
            foreach (var ejecucion in pendientes)
            {
                if (ejecucion is { Pid: { } pid, InicioProceso: { } inicio }) MatarHuerfano(ejecucion.Id, pid, inicio);
                ejecucion.Interrumpir(ahora);
            }
            var preparaciones = await OrquestadorPreparacion.RecuperarAsync(db, pendientes, ahora, cancelacion);
            await db.SaveChangesAsync(cancelacion);
            if (pendientes.Count > 0) _log.LogInformation("Al arrancar se han cerrado {Numero} ejecuciones a medias.", pendientes.Count);
            if (preparaciones > 0) _log.LogInformation("Al arrancar se han cortado {Numero} preparaciones a medias.", preparaciones);

            fotoPreparaciones = await db.Preparaciones.AsNoTracking()
                .Select(p => new FotoPreparacion(p.Id, p.Estado, p.EstadoAlFallar, p.Fin))
                .ToListAsync(cancelacion);
        }

        try
        {
            _bloqueo.LimpiarPropioCaducado(ahora);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning("No se ha podido revisar el bloqueo compartido al arrancar ({Fallo}).", DatosEnLog.Fallo(error));
        }
        LimpiarAntiguos(ahora);
        await LimpiarPreparacionesAsync(ahora, fotoPreparaciones, cancelacion);
        return true;
    }

    /// <summary>Procesa la ejecución en cola más antigua. Devuelve false si no había ninguna o si la cola la lleva otra API.</summary>
    public async Task<bool> ProcesarSiguienteAsync(CancellationToken cancelacion)
    {
        if (!_guardia.LlevaLaCola) return false;
        int? id;
        await using (var db = await _factory.CreateDbContextAsync(cancelacion))
            id = await db.EjecucionesAgente.Where(e => e.Estado == EstadoEjecucion.EnCola)
                .OrderBy(e => e.Id).Select(e => (int?)e.Id).FirstOrDefaultAsync(cancelacion);
        if (id is not { } siguiente) return false;

        try
        {
            await ProcesarAsync(siguiente, cancelacion);
        }
        catch (OperationCanceledException) when (cancelacion.IsCancellationRequested)
        {
            await CerrarAsync(siguiente, e => e.Interrumpir(_reloj.AhoraUtc));
            throw;
        }
        catch (Exception error)
        {
            _log.LogError("Fallo inesperado en la ejecución {Id}: {Detalle}", siguiente, DatosEnLog.Detalle(error));
            await CerrarAsync(siguiente, e => e.Fallar(_reloj.AhoraUtc, MensajesEjecucion.Inesperado));
        }
        return true;
    }

    /// <summary>
    /// Procesa la ejecución y, acabe como acabe (sin manejador, sin carpeta, por el tope, fallo o parada), suelta su entrada
    /// de memoria (<see cref="ColaEjecuciones.TomarEntrada"/>): las preguntas pegadas no se quedan en la cola.
    /// </summary>
    private async Task ProcesarAsync(int id, CancellationToken parada)
    {
        try
        {
            await ProcesarUnaAsync(id, parada);
        }
        finally
        {
            _cola.TomarEntrada(id);
        }
    }

    private async Task ProcesarUnaAsync(int id, CancellationToken parada)
    {
        using var ambito = _ambitos.CreateScope();
        var ejecucion = await LeerAsync(id, parada);
        if (ejecucion?.Estado != EstadoEjecucion.EnCola) return;

        var manejador = ColaEjecuciones.Manejador(ambito.ServiceProvider, ejecucion.Tarea);
        if (manejador is null)
        {
            await CambiarAsync(id, e => e.Fallar(_reloj.AhoraUtc, MensajesEjecucion.SinManejador));
            return;
        }
        if (!_rutas.HayCarpeta)
        {
            await CambiarAsync(id, e => e.Fallar(_reloj.AhoraUtc, RutasCurriculum.MensajeSinCarpeta));
            return;
        }
        if (!await CabeAsync(ejecucion, parada))
        {
            await CambiarAsync(id, e => e.Fallar(_reloj.AhoraUtc, MensajesEjecucion.TopeDiario));
            return;
        }

        var definicion = manejador.Definicion;
        using var bloqueo = await CogerBloqueoAsync(ejecucion, definicion, parada);
        if (bloqueo is null) return;

        using var corte = CancellationTokenSource.CreateLinkedTokenSource(parada);
        var hashRegistro = await HashAsync(ArchivoVigilado.Registro);
        var hashPerfil = await HashAsync(ArchivoVigilado.Perfil);
        var contexto = Contexto(ejecucion, definicion, hashRegistro);
        var empezada = await EmpezarAsync(id, corte, e =>
        {
            e.Empezar(_reloj.AhoraUtc, hashRegistro, hashPerfil);
            e.RutaLog = Path.GetFileName(contexto.RutaLog);
        });
        if (!empezada) return;

        // Hasta que se lanza Claude no se gasta nada: si acaba antes, con coste 0 (null contaría el presupuesto entero).
        var lanzado = false;
        try
        {
            PreparacionTarea preparacion;
            try
            {
                preparacion = await manejador.ConstruirAsync(ejecucion, contexto, corte.Token);
            }
            catch (ReglaNegocioException error)
            {
                // Sin Claude no ha gastado nada: con coste null contaría el presupuesto entero en el tope del día.
                await CambiarAsync(id, e => e.Fallar(_reloj.AhoraUtc, error.Message, 0m, hashRegistro, hashPerfil));
                return;
            }
            if (preparacion.Peticiones.Count == 0)
            {
                // Terminada sin Claude: no ha gastado nada. Los hashes se vuelven a mirar igual que con Claude.
                var sinClaude = preparacion.SinClaude!;
                var registroSinClaude = await HashAsync(ArchivoVigilado.Registro);
                var perfilSinClaude = await HashAsync(ArchivoVigilado.Perfil);
                // Si la han cancelado mientras se preparaba, queda Cancelada (también con coste 0), no Ok: basta con que
                // esté pedida en la BD (desde otra copia de la API, la vigilancia aún no habría cortado).
                var sinParada = !parada.IsCancellationRequested;
                await CambiarAsync(id, e =>
                {
                    if (sinParada && e.CancelacionPedida) e.ConfirmarCancelacion(_reloj.AhoraUtc, 0m, registroSinClaude, perfilSinClaude);
                    else e.Terminar(_reloj.AhoraUtc, 0m, null, null, sinClaude.Resumen, sinClaude.ResultadoJson, registroSinClaude, perfilSinClaude);
                }, sinClaude.Siguiente);
                return;
            }
            var peticiones = preparacion.Peticiones;
            if (!definicion.CabenLasPartes(peticiones))
            {
                // Es un fallo de código del manejador: no se lanza nada y no gasta.
                _log.LogError("La ejecución {Id} trae {Numero} peticiones que no caben en su tarea.", id, peticiones.Count);
                await CambiarAsync(id, e => e.Fallar(_reloj.AhoraUtc, MensajesEjecucion.PartesNoCaben, 0m, hashRegistro, hashPerfil));
                return;
            }
            // El máximo que se enseña es el de lo que de verdad se lanza (la suma de las partes), no el de la definición,
            // que sigue siendo el tope y la caducidad del bloqueo.
            var tiempoTotal = (int)peticiones.Aggregate(TimeSpan.Zero, (suma, p) => suma + p.TiempoMaximo).TotalSeconds;
            if (tiempoTotal > 0 && tiempoTotal != ejecucion.TiempoMaximoSegundos)
                await CambiarAsync(id, e => e.TiempoMaximoSegundos = tiempoTotal);
            // Solo las que pueden escribir (hoy, el Rastreo): lo que puede escribir lo ha apuntado el manejador al preparar.
            var foto = FotoCurriculum.Vigila(definicion)
                ? FotoCurriculum.Tomar(_rutas.Carpeta!, FotoCurriculum.Permitidas(ejecucion.Tarea, (await LeerAsync(id, corte.Token))?.ParametrosJson),
                    _escrituras)
                : null;
            var partes = new List<(PeticionClaude Peticion, RespuestaClaude Respuesta)>(peticiones.Count);
            var cortadaEntrePartes = false;
            // «Cancelar» desde otra copia de la API solo marca la BD: se vigila mientras corren todas las partes.
            using var finVigilancia = new CancellationTokenSource();
            var vigilancia = VigilarCancelacionAsync(id, corte, finVigilancia.Token);
            try
            {
                foreach (var peticion in peticiones)
                {
                    // Entre una parte y la siguiente: la cancelación (o la parada) que llega justo al acabar una no lanza otra.
                    if (partes.Count > 0 && corte.IsCancellationRequested)
                    {
                        cortadaEntrePartes = true;
                        break;
                    }
                    Task? anotar = null;
                    lanzado = true;
                    var respuesta = await _ejecutor.EjecutarAsync(peticion,
                        (pid, inicio) => anotar = CambiarAsync(id, e => e.AnotarProceso(pid, inicio)), corte.Token);
                    if (anotar is not null) await anotar;
                    partes.Add((peticion, respuesta));
                    // Sin uso no sale ninguna parte más: se paran todas, sin lanzarlas.
                    if (respuesta.Fallo is FalloClaude.Cancelado or FalloClaude.NoInstalado or FalloClaude.LimiteDeUso
                        || parada.IsCancellationRequested) break;
                }
            }
            finally
            {
                await finVigilancia.CancelAsync();
                await vigilancia;
            }

            var registroDespues = await HashAsync(ArchivoVigilado.Registro);
            var perfilDespues = await HashAsync(ArchivoVigilado.Perfil);
            // Una parte cortada sin coste (por tiempo, por ejemplo) deja el total sin saber: null cuenta el presupuesto entero.
            var coste = partes.Aggregate((decimal?)0m, (suma, p) => suma + p.Respuesta.CosteUsd);
            if (parada.IsCancellationRequested)
            {
                await CambiarAsync(id, e => e.Interrumpir(_reloj.AhoraUtc, coste));
                return;
            }
            if (cortadaEntrePartes || partes[^1].Respuesta.Fallo == FalloClaude.Cancelado)
            {
                await CambiarAsync(id, e =>
                {
                    if (e.CancelacionPedida) e.ConfirmarCancelacion(_reloj.AhoraUtc, coste, registroDespues, perfilDespues);
                    else e.Fallar(_reloj.AhoraUtc, MensajesEjecucion.Inesperado, coste, registroDespues, perfilDespues);
                });
                return;
            }
            // Después de la cancelación (una cancelada queda Cancelada): si ha cambiado algo de Curriculum que no le tocaba,
            // Error y su resultado no se aplica. El log, sin rutas.
            IReadOnlyList<string> cambios;
            try
            {
                cambios = foto?.Cambios() ?? [];
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.LogError("No se ha podido revisar Curriculum al terminar la ejecución {Id} ({Fallo}).", id, DatosEnLog.Fallo(error));
                await CambiarAsync(id, e => e.Fallar(_reloj.AhoraUtc, MensajesEjecucion.Inesperado, coste, registroDespues, perfilDespues));
                return;
            }
            if (cambios.Count > 0)
            {
                _log.LogWarning("La ejecución {Id} deja {Numero} cambios en Curriculum que no le tocaban: no se aplica.", id, cambios.Count);
                await CambiarAsync(id, e => e.Fallar(_reloj.AhoraUtc, FotoCurriculum.Mensaje(cambios), coste, registroDespues, perfilDespues));
                return;
            }

            foreach (var (peticion, respuesta) in partes.Where(p => !p.Respuesta.Correcta))
                _log.LogInformation("La ejecución {Id}{Parte} no ha salido: {Fallo} ({Detalle}).", id,
                    peticion.Parte is { } cual ? $" (parte {cual})" : "", respuesta.Fallo, respuesta.Detalle);
            // Las que no se han llegado a lanzar porque no se encuentra Claude o no queda uso, con ese mismo fallo, para que el
            // manejador reciba una por petición.
            var sinLanzar = partes[^1].Respuesta.Fallo == FalloClaude.LimiteDeUso ? FalloClaude.LimiteDeUso : FalloClaude.NoInstalado;
            partes.AddRange(peticiones.Skip(partes.Count).Select(p => (p, RespuestaClaude.Fallida(sinLanzar, "No se ha lanzado."))));

            var buenas = partes.Where(p => p.Respuesta.Correcta).ToList();
            if (buenas.Count == 0)
            {
                var (primera, fallida) = partes[0];
                var mensaje = MensajesEjecucion.De(fallida.Fallo ?? FalloClaude.ErrorDeClaude, primera.TiempoMaximo);
                await CambiarAsync(id, e => e.Fallar(_reloj.AhoraUtc, mensaje, coste, registroDespues, perfilDespues));
                return;
            }

            ResultadoTarea resultado;
            try
            {
                resultado = await manejador.AplicarPartesAsync(ejecucion, partes, CancellationToken.None);
            }
            catch (ReglaNegocioException error)
            {
                await CambiarAsync(id, e => e.Fallar(_reloj.AhoraUtc, error.Message, coste, registroDespues, perfilDespues));
                return;
            }
            // Como el coste: si alguna parte no los trae, no se sabe el total.
            var turnos = partes.Aggregate((int?)0, (suma, p) => suma + p.Respuesta.Turnos);
            await CambiarAsync(id, e => e.Terminar(_reloj.AhoraUtc, coste, turnos, buenas[^1].Respuesta.SesionId,
                resultado.Resumen, resultado.ResultadoJson, registroDespues, perfilDespues), resultado.Siguiente);
        }
        catch (OperationCanceledException) when (corte.IsCancellationRequested && !parada.IsCancellationRequested)
        {
            // Cancelada justo al empezar (mientras se montaba la petición o se lanzaba el proceso): no es un fallo.
            var registroDespues = await HashAsync(ArchivoVigilado.Registro);
            var perfilDespues = await HashAsync(ArchivoVigilado.Perfil);
            decimal? coste = lanzado ? null : 0m;
            await CambiarAsync(id, e =>
            {
                if (e.EsTerminal) return false;
                if (e.CancelacionPedida) e.ConfirmarCancelacion(_reloj.AhoraUtc, coste, registroDespues, perfilDespues);
                else e.Fallar(_reloj.AhoraUtc, MensajesEjecucion.Inesperado, coste, registroDespues, perfilDespues);
                return true;
            });
        }
        catch (OperationCanceledException) when (!lanzado && parada.IsCancellationRequested)
        {
            // La API se para mientras se preparaba: se interrumpe sin gasto (ProcesarSiguienteAsync ya la encuentra cerrada).
            await CerrarAsync(id, e => e.Interrumpir(_reloj.AhoraUtc, 0m));
            throw;
        }
        catch (Exception error) when (!lanzado && !parada.IsCancellationRequested)
        {
            _log.LogError("Fallo inesperado al preparar la ejecución {Id}: {Detalle}", id, DatosEnLog.Detalle(error));
            await CerrarAsync(id, e => e.Fallar(_reloj.AhoraUtc, MensajesEjecucion.Inesperado, 0m));
        }
        finally
        {
            _cola.Quitar(id);
        }
    }

    /// <summary>
    /// Coge el bloqueo compartido o espera (en cola, con <see cref="MotivoEspera.BloqueoOcupado"/>) mientras lo tenga
    /// otro. Null si la ejecución se ha cancelado o ha fallado mientras tanto.
    /// </summary>
    private async Task<ResultadoBloqueo?> CogerBloqueoAsync(EjecucionAgente ejecucion, DefinicionTarea definicion, CancellationToken parada)
    {
        var desde = _reloj.AhoraUtc;
        while (true)
        {
            var contenido = BloqueoEjecucion.DeLaApp(ejecucion.Tarea, ejecucion.Id, Environment.ProcessId, _reloj.AhoraUtc, definicion.TiempoMaximo);
            var intento = _bloqueo.Intentar(contenido, _reloj.AhoraUtc);
            if (intento.Cogido) return intento;

            var quien = intento.OcupadoPor!;
            if (_reloj.AhoraUtc - desde >= _opciones.EsperaMaximaBloqueo)
            {
                await CambiarAsync(ejecucion.Id, e =>
                {
                    if (e.Estado == EstadoEjecucion.EnCola) e.Fallar(_reloj.AhoraUtc, MensajesEjecucion.BloqueoDemasiadoTiempo(quien));
                });
                return null;
            }
            var sigue = await CambiarAsync(ejecucion.Id, e =>
            {
                if (e.Estado != EstadoEjecucion.EnCola) return false;
                if (e.Espera != MotivoEspera.BloqueoOcupado || e.QuienBloquea != quien) e.Esperar(MotivoEspera.BloqueoOcupado, quien);
                return true;
            });
            if (!sigue) return null;
            await Task.Delay(_opciones.IntervaloSondeo, parada);
        }
    }

    private async Task<bool> CabeAsync(EjecucionAgente ejecucion, CancellationToken cancelacion)
    {
        await using var db = await _factory.CreateDbContextAsync(cancelacion);
        var gasto = await ColaEjecuciones.LeerGastoAsync(db, _reloj.AhoraUtc, cancelacion);
        // Ella misma está en cola: su presupuesto no se cuenta dos veces.
        return ReglasGasto.CabeEnElTope(gasto.Dia.Gastado, gasto.Reservado - ejecucion.PresupuestoUsd, ejecucion.PresupuestoUsd,
            _opciones.TopeGastoDiarioUsd);
    }

    private ContextoTarea Contexto(EjecucionAgente ejecucion, DefinicionTarea definicion, string? hashRegistro)
    {
        var id = ejecucion.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var carpeta = definicion.Carpeta == CarpetaTrabajo.Curriculum ? _rutas.Carpeta! : Path.Combine(_opciones.CarpetaEjecuciones, id);
        // La Curriculum no se crea nunca (si faltara, no se habría cogido el bloqueo): solo la carpeta de la ejecución.
        if (definicion.Carpeta != CarpetaTrabajo.Curriculum) Directory.CreateDirectory(carpeta);
        Directory.CreateDirectory(_opciones.CarpetaLogs);
        // Con la fecha de alta: si la BD se vuelve a crear y los ids se repiten, no se mezclan logs de ejecuciones distintas.
        var log = $"{ClaveLog}{id}-{ejecucion.FechaAlta:yyyyMMdd-HHmmss}.log";
        return new ContextoTarea(carpeta, Path.Combine(_opciones.CarpetaLogs, log), _opciones.CarpetaDatos, hashRegistro);
    }

    /// <summary>Mientras corre, mira cada sondeo si alguien ha pedido cancelarla en la BD y, si es así, corta.</summary>
    private async Task VigilarCancelacionAsync(int id, CancellationTokenSource corte, CancellationToken fin)
    {
        try
        {
            while (!fin.IsCancellationRequested && !corte.IsCancellationRequested)
            {
                await Task.Delay(_opciones.IntervaloSondeo, fin);
                try
                {
                    await using var db = await _factory.CreateDbContextAsync(fin);
                    if (await db.EjecucionesAgente.AnyAsync(e => e.Id == id && e.CancelacionPedida, fin))
                    {
                        await corte.CancelAsync();
                        return;
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    // Un fallo puntual (BD ocupada, por ejemplo) no apaga la vigilancia: se mira en el siguiente sondeo.
                    _log.LogWarning(error, "No se ha podido mirar si hay que cancelar la ejecución {Id}; se reintenta.", id);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Ha acabado la ejecución.
        }
    }

    private async Task<string?> HashAsync(ArchivoVigilado archivo)
    {
        try
        {
            return await _lector.LeerHashAsync(archivo, CancellationToken.None);
        }
        catch (ReglaNegocioException)
        {
            // Bloqueado justo ahora: sin hash no hay aviso, pero tampoco un aviso falso.
            return null;
        }
    }

    private async Task<EjecucionAgente?> LeerAsync(int id, CancellationToken cancelacion)
    {
        await using var db = await _factory.CreateDbContextAsync(cancelacion);
        return await db.EjecucionesAgente.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, cancelacion);
    }

    private Task CambiarAsync(int id, Action<EjecucionAgente> cambio, PasoPreparacion? siguiente = null) =>
        CambiarAsync(id, e => { cambio(e); return true; }, siguiente);

    /// <summary>
    /// Lee la ejecución de nuevo, la cambia y la guarda, dentro del cerrojo de la cola. Sin parada: lo empezado se apunta.
    /// Si con el cambio termina y es el paso de una preparación, en el mismo guardado se apunta en la preparación y se
    /// encola <paramref name="siguiente"/> (<see cref="OrquestadorPreparacion.AlCerrarAsync"/>). Si otra petición ha
    /// cambiado la preparación entre medias (su token de concurrencia), se vuelve a leer todo y se repite.
    /// </summary>
    private async Task<bool> CambiarAsync(int id, Func<EjecucionAgente, bool> cambio, PasoPreparacion? siguiente = null)
    {
        await _cola.Cerrojo.WaitAsync(CancellationToken.None);
        try
        {
            for (var intento = 1; ; intento++)
            {
                await using var db = await _factory.CreateDbContextAsync(CancellationToken.None);
                var ejecucion = await db.EjecucionesAgente.FirstOrDefaultAsync(e => e.Id == id, CancellationToken.None);
                if (ejecucion is null) return false;
                var abierta = !ejecucion.EsTerminal;
                if (!cambio(ejecucion)) return false;
                EjecucionAgente? nueva = null;
                if (abierta && ejecucion.EsTerminal)
                    nueva = await OrquestadorPreparacion.AlCerrarAsync(db, ejecucion, siguiente, _cola, _log, _reloj.AhoraUtc, CancellationToken.None);
                try
                {
                    await db.SaveChangesAsync(CancellationToken.None);
                }
                catch (DbUpdateConcurrencyException) when (intento < IntentosGuardado)
                {
                    continue;
                }
                catch (DbUpdateConcurrencyException error)
                {
                    // Solo choca lo que toca una preparación, es decir, un cierre: no puede quedarse en curso.
                    _log.LogError(error, "La preparación de la ejecución {Id} ha cambiado entre medias {Veces} veces al cerrarla.", id, IntentosGuardado);
                    await CerrarTrasChoqueAsync(id, cambio, ejecucion.CosteUsd);
                    return true;
                }
                if (nueva is not null) _cola.Avisar(nueva.Id);
                return true;
            }
        }
        finally
        {
            _cola.Cerrojo.Release();
        }
    }

    /// <summary>Veces que se repite un cambio si otra petición ha cambiado su preparación entre medias.</summary>
    private const int IntentosGuardado = 3;

    /// <summary>
    /// Cuando cerrar una ejecución choca una y otra vez con su preparación (dentro del cerrojo): la cierra como se quería
    /// (<paramref name="cambio"/>: Ok con su resumen, Cancelada…; si no la cierra, Error con
    /// <see cref="MensajesEjecucion.Inesperado"/> y el coste que se sabe), sin encadenar nada, y en la misma transacción
    /// apunta su coste y su cierre en la preparación con UPDATE directos (<see cref="OrquestadorPreparacion.CerrarSinTokensAsync"/>).
    /// </summary>
    private async Task CerrarTrasChoqueAsync(int id, Func<EjecucionAgente, bool> cambio, decimal? coste)
    {
        await using var db = await _factory.CreateDbContextAsync(CancellationToken.None);
        var ejecucion = await db.EjecucionesAgente.FirstOrDefaultAsync(e => e.Id == id, CancellationToken.None);
        if (ejecucion is null || ejecucion.EsTerminal) return;
        var ahora = _reloj.AhoraUtc;
        if (!cambio(ejecucion) || !ejecucion.EsTerminal) ejecucion.Fallar(ahora, MensajesEjecucion.Inesperado, coste);
        await using var transaccion = await db.Database.BeginTransactionAsync(CancellationToken.None);
        // Solo la ejecución: la preparación no está en este contexto y no puede chocar.
        await db.SaveChangesAsync(CancellationToken.None);
        await OrquestadorPreparacion.CerrarSinTokensAsync(db, ejecucion, ahora, CancellationToken.None);
        await transaccion.CommitAsync(CancellationToken.None);
    }

    /// <summary>
    /// Pasa la ejecución de EnCola a EnCurso solo si nadie la ha tocado entre medias, también desde otra API sobre
    /// la misma BD (el cerrojo de la cola solo vale dentro de este proceso). La transición se reclama con un
    /// UPDATE condicionado dentro de una transacción: si otra API la ha cancelado justo antes, no toca ninguna fila
    /// y no se lanza nada. El corte se apunta dentro del cerrojo y antes de soltarlo: «Cancelar» de esta API
    /// siempre lo encuentra. La del paso 1 de una preparación la pasa a Redactando en el mismo guardado.
    /// </summary>
    private async Task<bool> EmpezarAsync(int id, CancellationTokenSource corte, Action<EjecucionAgente> empezar)
    {
        await _cola.Cerrojo.WaitAsync(CancellationToken.None);
        try
        {
            await using var db = await _factory.CreateDbContextAsync(CancellationToken.None);
            var ejecucion = await db.EjecucionesAgente.FirstOrDefaultAsync(e => e.Id == id, CancellationToken.None);
            if (ejecucion is null || ejecucion.Estado != EstadoEjecucion.EnCola || ejecucion.CancelacionPedida) return false;
            empezar(ejecucion);
            await OrquestadorPreparacion.AlEmpezarAsync(db, ejecucion, _reloj.AhoraUtc, CancellationToken.None);

            await using var transaccion = await db.Database.BeginTransactionAsync(CancellationToken.None);
            var reclamadas = await db.EjecucionesAgente
                .Where(e => e.Id == id && e.Estado == EstadoEjecucion.EnCola && !e.CancelacionPedida)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.Estado, EstadoEjecucion.EnCurso), CancellationToken.None);
            if (reclamadas == 0) return false;
            await db.SaveChangesAsync(CancellationToken.None);
            await transaccion.CommitAsync(CancellationToken.None);
            _cola.Registrar(id, corte);
            return true;
        }
        finally
        {
            _cola.Cerrojo.Release();
        }
    }

    /// <summary>Tras un fallo inesperado: si la ejecución no ha terminado, la cierra. Nunca lanza.</summary>
    private async Task CerrarAsync(int id, Action<EjecucionAgente> cierre)
    {
        try
        {
            await CambiarAsync(id, e =>
            {
                if (e.EsTerminal) return false;
                cierre(e);
                return true;
            });
        }
        catch (Exception error)
        {
            _log.LogError(error, "No se ha podido cerrar la ejecución {Id}.", id);
        }
    }

    private void MatarHuerfano(int id, int pid, DateTime inicio)
    {
        try
        {
            using var proceso = Process.GetProcessById(pid);
            var mismo = proceso.ProcessName.Equals("claude", StringComparison.OrdinalIgnoreCase)
                && Math.Abs((proceso.StartTime.ToUniversalTime() - inicio).TotalSeconds) < 2;
            if (!mismo) return;
            _log.LogWarning("Claude de la ejecución {Id} (pid {Pid}) seguía vivo al arrancar: se mata.", id, pid);
            proceso.Kill(entireProcessTree: true);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Ya no existe, o no se deja: nada que hacer.
        }
    }

    private void LimpiarAntiguos(DateTime ahoraUtc)
    {
        var limite = ahoraUtc - _opciones.Retencion;
        try
        {
            if (Directory.Exists(_opciones.CarpetaLogs))
                foreach (var log in new DirectoryInfo(_opciones.CarpetaLogs).EnumerateFiles($"{ClaveLog}*.log"))
                    if (log.LastWriteTimeUtc < limite) log.Delete();
            if (Directory.Exists(_opciones.CarpetaEjecuciones))
                foreach (var carpeta in new DirectoryInfo(_opciones.CarpetaEjecuciones).EnumerateDirectories())
                    if (carpeta.LastWriteTimeUtc < limite && (carpeta.Attributes & FileAttributes.ReparsePoint) == 0) carpeta.Delete(recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning("No se han podido borrar los logs antiguos de los agentes ({Fallo}).", DatosEnLog.Fallo(error));
        }
    }

    /// <summary>Lo que hace falta de una preparación para saber si su carpeta se queda.</summary>
    private sealed record FotoPreparacion(int Id, EstadoPreparacion Estado, EstadoPreparacion? EstadoAlFallar, DateTime? Fin)
    {
        /// <summary>
        /// Activa, fallida al publicar (sus documentos aprobados aún no están en la carpeta de la semana) o en reposo desde
        /// después de <paramref name="limite"/>.
        /// </summary>
        public bool SeConserva(DateTime limite) =>
            Preparacion.EstadosActivos.Contains(Estado) || Preparacion.EsFalloAlPublicar(Estado, EstadoAlFallar) || Fin is null || Fin >= limite;
    }

    /// <summary>Marca en el SQL de la consulta que vuelve a leer una preparación justo antes de borrar su carpeta.</summary>
    public const string EtiquetaReleerPreparacion = "Releer la preparación antes de borrar su carpeta";

    /// <summary>
    /// Borra las carpetas de las preparaciones (las copias del CV y la carta de cada vuelta, con datos personales) que llevan
    /// más de <see cref="OpcionesEjecutor.Retencion"/> en reposo: Lista, Cancelada, ConFallos o Error. Se quedan las activas
    /// y las que fallaron al publicar (<see cref="Preparacion.FalloAlPublicar"/>): sus documentos aprobados aún no están en
    /// la carpeta de la semana. Una carpeta sin preparación en la BD (de una BD anterior) se borra si lleva ese tiempo sin
    /// cambiar. Lo que no se llama como un id, o es un enlace, no se toca; si la carpeta de las preparaciones es un enlace,
    /// no se toca nada. Justo antes de borrar cada carpeta se vuelve a leer su preparación: si entre medias la han
    /// reintentado (esta API puede coger la cola con la web ya abierta), se queda.
    /// </summary>
    /// <param name="foto">Las preparaciones de la BD al arrancar.</param>
    private async Task LimpiarPreparacionesAsync(DateTime ahoraUtc, IReadOnlyList<FotoPreparacion> foto, CancellationToken cancelacion)
    {
        var limite = ahoraUtc - _opciones.Retencion;
        var conservar = foto.ToDictionary(p => p.Id, p => p.SeConserva(limite));
        IEnumerable<DirectoryInfo> carpetas;
        try
        {
            var raiz = new DirectoryInfo(_opciones.CarpetaPreparaciones);
            if (!raiz.Exists || (raiz.Attributes & FileAttributes.ReparsePoint) != 0) return;
            carpetas = raiz.EnumerateDirectories().ToList();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning("No se ha podido mirar la carpeta de las preparaciones ({Fallo}).", DatosEnLog.Fallo(error));
            return;
        }
        foreach (var carpeta in carpetas)
        {
            if ((carpeta.Attributes & FileAttributes.ReparsePoint) != 0
                || !int.TryParse(carpeta.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || id.ToString(CultureInfo.InvariantCulture) != carpeta.Name)
                continue;
            var borrar = conservar.TryGetValue(id, out var seQueda) ? !seQueda : carpeta.LastWriteTimeUtc < limite;
            if (!borrar || await SeConservaAhoraAsync(id, limite, cancelacion)) continue;
            try
            {
                carpeta.Delete(recursive: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Abierta en otro programa: se intenta en el siguiente arranque.
                _log.LogWarning("No se ha podido borrar la carpeta de la preparación {Id} ({Fallo}).", id, DatosEnLog.Fallo(error));
            }
        }
    }

    /// <summary>Vuelve a leer la preparación de la BD: si ahora se conserva (o es nueva con ese id), su carpeta no se borra.</summary>
    private async Task<bool> SeConservaAhoraAsync(int id, DateTime limite, CancellationToken cancelacion)
    {
        await using var db = await _factory.CreateDbContextAsync(cancelacion);
        var ahora = await db.Preparaciones.AsNoTracking().TagWith(EtiquetaReleerPreparacion).Where(p => p.Id == id)
            .Select(p => new FotoPreparacion(p.Id, p.Estado, p.EstadoAlFallar, p.Fin))
            .FirstOrDefaultAsync(cancelacion);
        return ahora?.SeConserva(limite) == true;
    }
}
