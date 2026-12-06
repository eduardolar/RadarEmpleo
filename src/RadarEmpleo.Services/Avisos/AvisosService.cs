using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Movil;

namespace RadarEmpleo.Services.Avisos;

/// <summary>
/// Los avisos al móvil (F12): la suscripción de cada móvil y el resumen del día, que sale una vez al día entre las 9:00 y las
/// 21:00 de Madrid (a las 9:00 o, si el PC estaba apagado, al arrancar) y solo si hay algo pendiente. Solo lleva números.
/// Es un singleton por los reintentos, que solo viven en memoria.
/// </summary>
public sealed class AvisosService(IDbContextFactory<AppDbContext> factory, IClock reloj, IEmisorAvisos emisor, ILogger<AvisosService> log)
{
    /// <summary>Lo que se espera tras un aviso que no ha salido antes de volver a intentarlo.</summary>
    public static readonly TimeSpan EsperaTrasFallo = TimeSpan.FromMinutes(10);

    /// <summary>Intentos de un día: tras este número de fallos, el resumen de ese día ya no sale.</summary>
    public const int IntentosAlDia = 3;

    /// <summary>Lo que el servicio de avisos guarda el aviso si el móvil está apagado.</summary>
    public static readonly TimeSpan Vigencia = TimeSpan.FromHours(12);

    private readonly Lock _cerrojo = new();
    private readonly Dictionary<int, (DateOnly Dia, int Fallos, DateTime Siguiente)> _fallos = [];

    /// <summary>
    /// Guarda la suscripción del móvil (la que tuviera antes, fuera). 400 si no es de un navegador o sus claves no valen; 409
    /// si el móvil se acaba de desvincular.
    /// </summary>
    public async Task SuscribirAsync(int dispositivoId, SuscribirAvisosRequest datos, CancellationToken cancelacion = default)
    {
        var endpoint = ReglasAvisos.ValidarEndpoint(datos.Endpoint);
        var (p256dh, auth) = ReglasAvisos.ValidarClaves(datos.Keys?.P256dh, datos.Keys?.Auth);
        for (var intento = 1; ; intento++)
        {
            await using var db = await factory.CreateDbContextAsync(cancelacion);
            if (!await db.DispositivosMovil.AnyAsync(d => d.Id == dispositivoId && d.FechaRevocado == null, cancelacion))
                throw new ReglaNegocioException(MensajesAvisos.MovilDesvinculado, CodigosMovil.NoVinculado);
            var suscripcion = await db.SuscripcionesAviso.SingleOrDefaultAsync(s => s.DispositivoMovilId == dispositivoId, cancelacion);
            if (suscripcion is null) db.SuscripcionesAviso.Add(suscripcion = new SuscripcionAviso { DispositivoMovilId = dispositivoId });
            // Una suscripción nueva recibe el resumen de hoy si aún toca: así se ve que funciona.
            (suscripcion.Endpoint, suscripcion.P256dh, suscripcion.Auth, suscripcion.FechaAlta, suscripcion.UltimoResumen) =
                (endpoint, p256dh, auth, reloj.AhoraUtc, null);
            try
            {
                await db.SaveChangesAsync(cancelacion);
                return;
            }
            catch (DbUpdateException e) when (intento == 1 && ErroresBaseDatos.EsViolacionUnica(e, out _))
            {
                // Otra petición del mismo móvil la ha creado a la vez: se vuelve a intentar, ya como cambio de esa.
            }
        }
    }

    /// <summary>Quita la suscripción del móvil, si la tenía.</summary>
    public async Task QuitarAsync(int dispositivoId, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        await db.SuscripcionesAviso.Where(s => s.DispositivoMovilId == dispositivoId).ExecuteDeleteAsync(cancelacion);
    }

    /// <summary>
    /// Manda el resumen de hoy a las suscripciones que aún no lo tienen, si es hora (<see cref="ReglasAvisos.EnHoraDeResumen"/>).
    /// Sin nada pendiente, no manda nada y el día queda atendido. Una suscripción caducada se borra; tras un fallo se reintenta
    /// a los <see cref="EsperaTrasFallo"/>, hasta <see cref="IntentosAlDia"/> veces. Devuelve cuántos avisos han salido.
    /// </summary>
    public async Task<int> EnviarResumenSiTocaAsync(CancellationToken cancelacion = default)
    {
        var ahora = reloj.AhoraUtc;
        if (!ReglasAvisos.EnHoraDeResumen(ahora)) return 0;
        var hoy = ReglasRecordatorio.DiaMadrid(ahora);

        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var pendientes = (await db.SuscripcionesAviso
                .Where(s => s.DispositivoMovil!.FechaRevocado == null && (s.UltimoResumen == null || s.UltimoResumen != hoy))
                .OrderBy(s => s.Id)
                .ToListAsync(cancelacion))
            .Where(s => PuedeIntentar(s.Id, hoy, ahora)).ToList();
        if (pendientes.Count == 0) return 0;

        var texto = await TextoResumenAsync(db, hoy, cancelacion);
        var enviados = 0;
        foreach (var suscripcion in pendientes)
        {
            if (texto is null)
            {
                suscripcion.UltimoResumen = hoy;
                continue;
            }
            ResultadoAviso resultado;
            try
            {
                resultado = await emisor.EnviarAsync(new DestinoAviso(suscripcion.Endpoint, suscripcion.P256dh, suscripcion.Auth),
                    Contenido(texto), Vigencia, cancelacion);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Una suscripción que no se puede cifrar (o las claves que no se leen) no corta la pasada de las demás.
                log.LogWarning("No se ha podido mandar el resumen del día ({Fallo}).", DatosEnLog.Fallo(e));
                resultado = ResultadoAviso.Fallo;
            }
            switch (resultado)
            {
                case ResultadoAviso.Entregado:
                    suscripcion.UltimoResumen = hoy;
                    enviados++;
                    break;
                case ResultadoAviso.Caducada:
                    log.LogInformation("La suscripción a los avisos del móvil {Id} ha caducado: se borra.", suscripcion.DispositivoMovilId);
                    db.SuscripcionesAviso.Remove(suscripcion);
                    break;
                default:
                    if (ApuntarFallo(suscripcion.Id, hoy, ahora) >= IntentosAlDia) suscripcion.UltimoResumen = hoy;
                    break;
            }
            // Tras cada aviso, y sin cancelar: si algo corta la pasada, los móviles ya avisados no lo vuelven a recibir.
            await db.SaveChangesAsync(CancellationToken.None);
        }
        await db.SaveChangesAsync(CancellationToken.None);
        return enviados;
    }

    /// <summary>
    /// El texto del resumen de hoy, solo con números: los recordatorios y seguimientos pendientes hasta el final del día
    /// (también los atrasados) y los envíos que esperan en el PC. Null si no hay nada.
    /// </summary>
    private static async Task<string?> TextoResumenAsync(AppDbContext db, DateOnly hoy, CancellationToken cancelacion)
    {
        var manana = Fechas.MedianocheMadridEnUtc(hoy.AddDays(1).ToDateTime(TimeOnly.MinValue));
        var tipos = await db.Recordatorios.Where(ReglasRecordatorio.SeEnsena).Where(r => !r.Hecho && r.FechaHora < manana)
            .Select(r => r.Tipo).ToListAsync(cancelacion);
        var envios = await db.Envios.CountAsync(e => ReglasAvisos.EstadosEsperanTuOk.Contains(e.Estado), cancelacion);
        var seguimientos = tipos.Count(t => t == TipoRecordatorio.Seguimiento);
        return ReglasAvisos.Texto(tipos.Count - seguimientos, seguimientos, envios);
    }

    /// <summary>
    /// El aviso como lo entiende el service worker de Angular (<c>SwPush</c>): el título, el texto y, al tocarlo, abrir Inicio.
    /// Con la misma etiqueta, el de un día sustituye al del anterior.
    /// </summary>
    public static string Contenido(string texto) => JsonSerializer.Serialize(new
    {
        notification = new
        {
            title = "RadarEmpleo",
            body = texto,
            tag = "resumen-diario",
            data = new { onActionClick = new { @default = new { operation = "navigateLastFocusedOrOpen", url = "/" } } }
        }
    });

    private bool PuedeIntentar(int id, DateOnly hoy, DateTime ahora)
    {
        lock (_cerrojo) return !_fallos.TryGetValue(id, out var f) || f.Dia != hoy || ahora >= f.Siguiente;
    }

    private int ApuntarFallo(int id, DateOnly hoy, DateTime ahora)
    {
        lock (_cerrojo)
        {
            var fallos = _fallos.TryGetValue(id, out var f) && f.Dia == hoy ? f.Fallos + 1 : 1;
            _fallos[id] = (hoy, fallos, ahora + EsperaTrasFallo);
            return fallos;
        }
    }
}
