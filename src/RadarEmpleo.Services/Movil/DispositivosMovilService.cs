using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Services.Movil;

/// <summary>Sección <c>Movil</c> de appsettings (F12).</summary>
public sealed class OpcionesMovil
{
    public const string Seccion = "Movil";

    /// <summary>
    /// El nombre del PC en la tailnet, sin <c>https://</c> ni barra (p. ej. «radar-pc.tail0000.ts.net»): de ella sale la
    /// dirección del QR. Va en <c>appsettings.Local.json</c>. Vacía: no se puede vincular ningún móvil.
    /// </summary>
    public string? DireccionRemota { get; set; }
}

/// <summary>Los códigos fijos (extensión <c>codigo</c> del ProblemDetails) de la vinculación de los móviles.</summary>
public static class CodigosMovil
{
    /// <summary>El 401 del remoto: la petición no trae el token de un móvil vinculado (o lo han desvinculado).</summary>
    public const string NoVinculado = "MovilNoVinculado";
    public const string SinDireccion = "MovilSinDireccion";
    public const string CodigoNoValido = "CodigoNoValido";
    public const string CodigoUsado = "CodigoUsado";
    public const string CodigoCaducado = "CodigoCaducado";
}

/// <summary>
/// Los móviles vinculados (F12). El PC crea un código de un solo uso para el QR (<see cref="CrearVinculo"/>: uno a la vez,
/// solo en memoria y 10 minutos); el móvil lo canjea por su token (<see cref="CanjearAsync"/>), que solo se ve esa vez. De
/// los dos solo se guarda el SHA-256, así que el token se valida buscando su hash por el índice único
/// (<see cref="ValidarAsync"/>), sin comparar cadenas. Es un singleton por el código pendiente.
/// </summary>
public sealed class DispositivosMovilService(IDbContextFactory<AppDbContext> factory, IClock reloj, IOptions<OpcionesMovil> opciones,
    ILogger<DispositivosMovilService> log)
{
    private readonly Lock _cerrojo = new();
    private readonly LimiteCanjear _limite = new();
    private CodigoPendiente? _pendiente;

    private sealed class CodigoPendiente(string hash, string nombre, DateTime caduca)
    {
        public string Hash { get; } = hash;
        public string Nombre { get; } = nombre;
        public DateTime Caduca { get; } = caduca;
        public bool Usado { get; set; }
    }

    /// <summary>La dirección del PC en Tailscale tal como irá en el QR, o null si falta o no vale.</summary>
    public ConfiguracionMovilDto Configuracion() => new(ReglasMovil.DireccionValida(opciones.Value.DireccionRemota));

    /// <summary>
    /// Un código nuevo para vincular un móvil con <paramref name="nombre"/>; el anterior, si lo había, deja de valer. 400 si
    /// el nombre no vale; 409 sin <c>Movil:DireccionRemota</c>.
    /// </summary>
    public VinculoMovilDto CrearVinculo(string? nombre)
    {
        var limpio = ReglasMovil.NormalizarNombre(nombre);
        var direccion = ReglasMovil.DireccionValida(opciones.Value.DireccionRemota)
            ?? throw new ReglaNegocioException(DispositivosMovilMensajes.SinDireccion, CodigosMovil.SinDireccion);
        var codigo = NuevoSecreto();
        var caduca = reloj.AhoraUtc + ReglasMovil.VigenciaCodigo;
        lock (_cerrojo) _pendiente = new CodigoPendiente(ReglasMovil.Hash(codigo), limpio, caduca);
        // En el fragmento (#): el navegador no lo manda al servidor.
        return new VinculoMovilDto($"https://{direccion}/vincular#c={codigo}", caduca);
    }

    /// <summary>
    /// Canjea el código del QR por el token de un móvil nuevo. 409 si el código no vale, ya se ha usado o ha caducado (y un
    /// aviso en el log con el motivo, nunca con el código). Tras <see cref="LimiteCanjear.PorMinuto"/> fallos con un código
    /// bien formado en un minuto, lo que no vale da <see cref="DemasiadosIntentosException"/> (429) sin decir por qué; el
    /// código bueno y vigente se canjea igual (D58). Un código mal formado no cuenta. Si el móvil ya estaba vinculado y manda su <paramref name="tokenAnterior"/>, ese móvil queda
    /// desvinculado en la misma operación: al escanear un QR nuevo, el token viejo deja de valer (si el canje falla, sigue).
    /// </summary>
    public async Task<MovilVinculadoDto> CanjearAsync(string? codigo, string? tokenAnterior = null)
    {
        var hash = ReglasMovil.FormatoValido(codigo) ? ReglasMovil.Hash(codigo!) : null;
        DateTime ahora;
        CodigoPendiente pendiente;
        lock (_cerrojo)
        {
            // La hora, con el cerrojo tomado: así el límite ve los canjes en orden.
            ahora = reloj.AhoraUtc;
            if (hash is null) throw CanjeFallido(DispositivosMovilMensajes.CodigoNoValido, CodigosMovil.CodigoNoValido);
            // Primero el código: el bueno y vigente vale aunque el límite esté agotado, así que unos códigos falsos no
            // impiden vincular. Solo lo que no vale pasa por el límite y cuenta como fallo.
            if (_pendiente is not { Usado: false } bueno || ahora >= bueno.Caduca || !MismoHash(bueno.Hash, hash))
            {
                if (_limite.Comprobar(ahora) is { } rechazo)
                {
                    // Una vez por bloqueo: una ráfaga no llena el log.
                    if (rechazo.Primero) log.LogWarning("Canje rechazado: demasiados intentos fallidos de vincular un móvil.");
                    throw new DemasiadosIntentosException(DispositivosMovilMensajes.DemasiadosIntentos, rechazo.Espera);
                }
                if (_pendiente is null || !MismoHash(_pendiente.Hash, hash))
                    throw Fallo(DispositivosMovilMensajes.CodigoNoValido, CodigosMovil.CodigoNoValido);
                throw _pendiente.Usado
                    ? Fallo(DispositivosMovilMensajes.CodigoUsado, CodigosMovil.CodigoUsado)
                    : Fallo(DispositivosMovilMensajes.CodigoCaducado, CodigosMovil.CodigoCaducado);
            }
            pendiente = bueno;
            // Usado ya antes de guardar: otro canje a la vez con el mismo código da «ya usado».
            pendiente.Usado = true;
        }

        var token = NuevoSecreto();
        var dispositivo = new DispositivoMovil { Nombre = pendiente.Nombre, HashToken = ReglasMovil.Hash(token), FechaAlta = ahora };
        try
        {
            await using var db = await factory.CreateDbContextAsync();
            await using var transaccion = await db.Database.BeginTransactionAsync();
            if (ReglasMovil.FormatoValido(tokenAnterior))
            {
                var hashAnterior = ReglasMovil.Hash(tokenAnterior!);
                await db.DispositivosMovil.Where(d => d.HashToken == hashAnterior && d.FechaRevocado == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.FechaRevocado, (DateTime?)ahora));
            }
            db.DispositivosMovil.Add(dispositivo);
            await db.SaveChangesAsync();
            await transaccion.CommitAsync();
        }
        catch
        {
            // No se ha vinculado: el código vuelve a valer (si no ha caducado ni lo ha sustituido otro) para reintentarlo.
            lock (_cerrojo) pendiente.Usado = false;
            throw;
        }
        return new MovilVinculadoDto(dispositivo.Id, dispositivo.Nombre, token);

        // Un código bien formado que no vale: cuenta para el límite (se llama con el cerrojo tomado). También el ya usado: es
        // el bueno de antes, y así repetirlo tampoco sirve para probar sin límite.
        ReglaNegocioException Fallo(string mensaje, string codigoError)
        {
            _limite.ApuntarFallo(ahora);
            return CanjeFallido(mensaje, codigoError);
        }
    }

    /// <summary>
    /// El id del móvil vinculado (y no desvinculado) con ese token, o null. Apunta el último uso como mucho una vez por
    /// minuto (<see cref="ApuntarUsoAsync"/>).
    /// </summary>
    public async Task<int?> ValidarAsync(string? token, CancellationToken cancelacion = default)
    {
        if (!ReglasMovil.FormatoValido(token)) return null;
        var hash = ReglasMovil.Hash(token!);
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var movil = await db.DispositivosMovil.AsNoTracking()
            .Where(d => d.HashToken == hash && d.FechaRevocado == null)
            .Select(d => new { d.Id, d.UltimoUso })
            .FirstOrDefaultAsync(cancelacion);
        if (movil is null) return null;

        var ahora = reloj.AhoraUtc;
        if (ReglasMovil.TocaApuntarUso(movil.UltimoUso, ahora)) await ApuntarUsoAsync(db, movil.Id, ahora, cancelacion);
        return movil.Id;
    }

    /// <summary>
    /// Apunta el último uso del móvil si no se ha apuntado en el último minuto. La condición va en la misma escritura: dos
    /// peticiones a la vez no lo apuntan dos veces. Si no se puede (la BD está bloqueada), lo deja en el log y la petición
    /// sigue: apuntar el uso nunca la tumba.
    /// </summary>
    private async Task ApuntarUsoAsync(AppDbContext db, int id, DateTime ahora, CancellationToken cancelacion)
    {
        var limite = ahora - ReglasMovil.IntervaloUltimoUso;
        try
        {
            await db.DispositivosMovil.Where(d => d.Id == id && (d.UltimoUso == null || d.UltimoUso <= limite))
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.UltimoUso, (DateTime?)ahora), cancelacion);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "No se ha podido apuntar el último uso del móvil {Id}; la petición sigue.", id);
        }
    }

    /// <summary>Los móviles vinculados (sin los desvinculados), el último primero.</summary>
    public async Task<List<DispositivoMovilDto>> ListarAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.DispositivosMovil.AsNoTracking()
            .Where(d => d.FechaRevocado == null)
            .OrderByDescending(d => d.Id)
            .Select(d => new DispositivoMovilDto(d.Id, d.Nombre, d.FechaAlta, d.UltimoUso))
            .ToListAsync();
    }

    /// <summary>Desvincula un móvil: su token deja de valer al momento. False si no existe o ya estaba desvinculado.</summary>
    public async Task<bool> DesvincularAsync(int id)
    {
        var ahora = reloj.AhoraUtc;
        await using var db = await factory.CreateDbContextAsync();
        return await db.DispositivosMovil.Where(d => d.Id == id && d.FechaRevocado == null)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.FechaRevocado, (DateTime?)ahora)) > 0;
    }

    /// <summary>El 409 de un canje que no vale, con su aviso en el log: el motivo, sin el código.</summary>
    private ReglaNegocioException CanjeFallido(string mensaje, string codigo)
    {
        log.LogWarning("Intento fallido de vincular un móvil: {Motivo}.", codigo);
        return new ReglaNegocioException(mensaje, codigo);
    }

    private static string NuevoSecreto() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(ReglasMovil.BytesSecreto));

    private static bool MismoHash(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));
}
