using System.Text.Json;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Correo;

/// <summary>
/// La máquina de estados de la conexión del correo (apartado 2.3 del plan de la F9). Lo que habla con Microsoft es
/// <see cref="IIdentidadCorreo"/>; aquí solo se decide el estado, que se recuerda entre arranques con
/// <c>cuenta.json</c> (dirección y nombre, nunca el token) junto a la caché del token. Nunca escribe en el log el token
/// ni el código.
/// </summary>
public sealed class ConexionCorreo : IConexionCorreo, IDisposable
{
    public const string ArchivoCuenta = "cuenta.json";

    public const string MensajeSinConfigurar = "El correo no está configurado: falta registrar la app en Microsoft (Correo:ClientId).";
    public const string MensajeNoConectado = "Conecta tu correo en Ajustes para poder enviar.";
    public const string MotivoCaducado = "Microsoft pide volver a iniciar sesión: conecta otra vez tu correo.";
    public const string MotivoFalloInesperado = "No se ha podido conectar el correo. Vuelve a intentarlo.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly OpcionesCorreo _opciones;
    private readonly IIdentidadCorreo _identidad;
    private readonly ILogger<ConexionCorreo> _log;
    private readonly string _rutaCuenta;
    private readonly Lock _cerrojo = new();
    private EstadoCorreo _estado;
    private Intento? _intento;

    /// <summary>Un intento de conectar: si deja de ser <see cref="_intento"/> (cancelado), su resultado se ignora.</summary>
    private sealed class Intento
    {
        public CancellationTokenSource Cancelar { get; } = new();
        public TaskCompletionSource<EstadoCorreo> Codigo { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public ConexionCorreo(OpcionesCorreo opciones, IIdentidadCorreo identidad, ILogger<ConexionCorreo> log)
    {
        _opciones = opciones;
        _identidad = identidad;
        _log = log;
        _rutaCuenta = Path.Combine(opciones.CarpetaTokenEfectiva(), ArchivoCuenta);
        _estado = !opciones.Configurado ? EstadoCorreo.SinConfigurar
            : LeerCuenta() is { } cuenta ? Conectado(cuenta)
            : EstadoCorreo.Desconectado;
    }

    public EstadoCorreo Estado()
    {
        lock (_cerrojo) return _estado;
    }

    public async Task<EstadoCorreo> EmpezarAsync(CancellationToken cancelacion)
    {
        Intento intento;
        var nuevo = false;
        lock (_cerrojo)
        {
            ExigirConfigurado();
            if (_estado.Estado == EstadoConexionCorreo.Conectado) return _estado;
            if (_intento is null)
            {
                _intento = new Intento();
                nuevo = true;
            }
            intento = _intento;
        }
        if (nuevo) _ = Task.Run(() => ConectarAsync(intento));
        return await intento.Codigo.Task.WaitAsync(cancelacion);
    }

    private async Task ConectarAsync(Intento intento)
    {
        EstadoCorreo final;
        try
        {
            var cuenta = await _identidad.ConectarAsync(codigo =>
            {
                var conectando = new EstadoCorreo(EstadoConexionCorreo.Conectando, codigo.Codigo, codigo.Url, codigo.ExpiraEnUtc);
                lock (_cerrojo)
                {
                    if (_intento != intento) return Task.CompletedTask;
                    _estado = conectando;
                }
                intento.Codigo.TrySetResult(conectando);
                return Task.CompletedTask;
            }, intento.Cancelar.Token);
            final = Conectado(cuenta);
            lock (_cerrojo)
            {
                // Cancelado mientras tanto: no se apunta la cuenta (sin cuenta.json no se usa el token).
                if (_intento == intento) GuardarCuenta(cuenta);
            }
            _log.LogInformation("Correo conectado.");
        }
        catch (OperationCanceledException) when (intento.Cancelar.IsCancellationRequested)
        {
            final = EstadoCorreo.Desconectado;
        }
        catch (ConexionCorreoException error)
        {
            final = new EstadoCorreo(EstadoConexionCorreo.Error, Motivo: error.Message);
            _log.LogWarning("No se ha podido conectar el correo: {Motivo}", error.Message);
        }
        catch (Exception error)
        {
            // En segundo plano: nada puede salir de aquí sin dejar la conexión colgada en «Conectando».
            final = new EstadoCorreo(EstadoConexionCorreo.Error, Motivo: MotivoFalloInesperado);
            _log.LogError("Fallo inesperado al conectar el correo ({Tipo}).", error.GetType().Name);
        }

        lock (_cerrojo)
        {
            if (_intento != intento) return;
            _estado = final;
            _intento = null;
        }
        intento.Codigo.TrySetResult(final);
    }

    public EstadoCorreo Cancelar()
    {
        Intento? intento;
        EstadoCorreo estado;
        lock (_cerrojo)
        {
            intento = _intento;
            if (intento is null) return _estado;
            _intento = null;
            estado = _estado = EstadoCorreo.Desconectado;
        }
        intento.Cancelar.Cancel();
        intento.Codigo.TrySetResult(estado);
        return estado;
    }

    public async Task<EstadoCorreo> DesconectarAsync(CancellationToken cancelacion)
    {
        lock (_cerrojo)
        {
            if (!_opciones.Configurado) return _estado;
        }
        Cancelar();
        try
        {
            await _identidad.QuitarAsync(cancelacion);
        }
        catch (ConexionCorreoException error)
        {
            throw new ReglaNegocioException(error.Message);
        }
        lock (_cerrojo)
        {
            if (File.Exists(_rutaCuenta)) File.Delete(_rutaCuenta);
            if (_intento is null) _estado = EstadoCorreo.Desconectado;
            _log.LogInformation("Correo desconectado.");
            return _estado;
        }
    }

    public async Task<TokenCorreo> TokenAsync(CancellationToken cancelacion)
    {
        EstadoCorreo conectado;
        lock (_cerrojo)
        {
            ExigirConfigurado();
            if (_estado.Estado != EstadoConexionCorreo.Conectado) throw NoConectado();
            conectado = _estado;
        }

        string? token;
        try
        {
            token = await _identidad.TokenSilenciosoAsync(cancelacion);
        }
        catch (ConexionCorreoException error)
        {
            throw new ReglaNegocioException(error.Message);
        }
        if (token is null)
        {
            lock (_cerrojo)
            {
                if (_estado == conectado)
                    _estado = conectado with { Estado = EstadoConexionCorreo.Caducado, Motivo = MotivoCaducado };
            }
            _log.LogInformation("El permiso del correo ha caducado.");
            throw NoConectado();
        }
        return new TokenCorreo(token, conectado.Cuenta!);
    }

    public void Dispose() => Cancelar();

    private void ExigirConfigurado()
    {
        if (!_opciones.Configurado) throw new ReglaNegocioException(MensajeSinConfigurar, CodigosCorreo.SinConfigurar);
    }

    private static ReglaNegocioException NoConectado() => new(MensajeNoConectado, CodigosCorreo.NoConectado);

    private static EstadoCorreo Conectado(CuentaCorreo cuenta) =>
        new(EstadoConexionCorreo.Conectado, Cuenta: cuenta.Direccion, Nombre: cuenta.Nombre);

    /// <summary>La cuenta apuntada, o null si no hay o no se entiende (entonces hay que volver a conectar).</summary>
    private CuentaCorreo? LeerCuenta()
    {
        try
        {
            if (!File.Exists(_rutaCuenta)) return null;
            var cuenta = JsonSerializer.Deserialize<CuentaCorreo>(File.ReadAllText(_rutaCuenta), Json);
            return string.IsNullOrWhiteSpace(cuenta?.Direccion) ? null : cuenta;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            _log.LogWarning("No se ha podido leer {Archivo} del correo ({Tipo}).", ArchivoCuenta, error.GetType().Name);
            return null;
        }
    }

    /// <summary>Escribe <c>cuenta.json</c> entero o nada (temporal y mover).</summary>
    private void GuardarCuenta(CuentaCorreo cuenta)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_rutaCuenta)!);
        var temporal = _rutaCuenta + ".tmp";
        File.WriteAllText(temporal, JsonSerializer.Serialize(cuenta, Json));
        File.Move(temporal, _rutaCuenta, overwrite: true);
    }
}
