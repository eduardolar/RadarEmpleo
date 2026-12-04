using System.Text.Json;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Correo;

/// <summary>
/// La máquina de estados de la conexión del correo (apartado 2.3 del plan de la F9). Lo que habla con Microsoft es
/// <see cref="IIdentidadCorreo"/>; aquí solo se decide el estado, que se recuerda entre arranques con
/// <c>cuenta.json</c> (dirección, nombre e id de la cuenta en MSAL, nunca el token) junto a la caché del token. Nunca
/// escribe en el log el token ni el código.
/// </summary>
public sealed class ConexionCorreo : IConexionCorreo, IDisposable
{
    public const string ArchivoCuenta = "cuenta.json";

    /// <summary>La caché del token que deja MSAL en la misma carpeta.</summary>
    public const string ArchivoCacheMsal = "msal.cache";

    public const string MensajeSinConfigurar = "El correo no está configurado: falta registrar la app en Microsoft (Correo:ClientId).";
    public const string MensajeNoConectado = "Conecta tu correo en Ajustes para poder enviar.";
    public const string MotivoCaducado = "Microsoft pide volver a iniciar sesión: conecta otra vez tu correo.";
    public const string MotivoFalloInesperado = "No se ha podido conectar el correo. Vuelve a intentarlo.";
    public const string MotivoCuentaNoGuardada = "No se ha podido guardar la cuenta del correo en el disco. Vuelve a intentarlo.";
    public const string MensajeCuentaNoBorrada = "No se ha podido borrar la cuenta guardada del correo. Vuelve a intentarlo.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly OpcionesCorreo _opciones;
    private readonly IIdentidadCorreo _identidad;
    private readonly ILogger<ConexionCorreo> _log;
    private readonly string _rutaCuenta;
    private readonly Lock _cerrojo = new();
    private EstadoCorreo _estado;
    private CuentaCorreo? _cuenta;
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
        if (!opciones.Configurado)
        {
            _estado = EstadoCorreo.SinConfigurar;
            return;
        }
        _cuenta = LeerCuenta();
        _estado = _cuenta is null ? EstadoCorreo.Desconectado
            // Un cuenta.json sin el id de MSAL (de antes) no dice qué cuenta de la caché usar: hay que volver a conectar.
            : string.IsNullOrWhiteSpace(_cuenta.IdCuenta) ? Conectado(_cuenta) with { Estado = EstadoConexionCorreo.Caducado, Motivo = MotivoCaducado }
            : Conectado(_cuenta);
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
        CuentaCorreo? cuenta = null;
        EstadoCorreo final;
        try
        {
            cuenta = await _identidad.ConectarAsync(codigo =>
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

        // La cuenta se apunta y el estado se fija bajo el mismo cerrojo que Cancelar: o queda conectada con su
        // cuenta.json, o (cancelado) no queda ni lo uno ni lo otro.
        bool obsoleto;
        lock (_cerrojo)
        {
            obsoleto = _intento != intento;
            if (!obsoleto && cuenta is not null)
            {
                try
                {
                    GuardarCuenta(cuenta);
                    _cuenta = cuenta;
                    _log.LogInformation("Correo conectado.");
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    final = new EstadoCorreo(EstadoConexionCorreo.Error, Motivo: MotivoCuentaNoGuardada);
                    _log.LogError("No se ha podido guardar {Archivo} del correo ({Tipo}).", ArchivoCuenta, error.GetType().Name);
                }
            }
            if (!obsoleto)
            {
                _estado = final;
                _intento = null;
            }
        }
        // Cancelado (o sustituido) cuando MSAL quizá ya había guardado el token: se quita, para que no quede en la caché
        // un token sin cuenta.json que nadie puede borrar. Salvo que otro intento haya conectado mientras tanto.
        if (obsoleto)
        {
            if (Estado().Estado != EstadoConexionCorreo.Conectado) await QuitarSinFallarAsync();
            return;
        }
        intento.Codigo.TrySetResult(final);
    }

    private async Task QuitarSinFallarAsync()
    {
        try
        {
            await _identidad.QuitarAsync(CancellationToken.None);
        }
        catch (ConexionCorreoException error)
        {
            _log.LogWarning("No se ha podido quitar el token de un intento cancelado: {Motivo}", error.Message);
        }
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

    /// <summary>
    /// Quita la cuenta de MSAL y borra <c>cuenta.json</c>. Aunque Microsoft o la caché fallen, <c>cuenta.json</c> se
    /// borra (sin él, el token no se usa); el fallo se dice después. Sin <c>ClientId</c> no hay MSAL que abrir: se borran
    /// los dos archivos que hubiera de cuando estaba configurado.
    /// </summary>
    public async Task<EstadoCorreo> DesconectarAsync(CancellationToken cancelacion)
    {
        if (!_opciones.Configurado)
        {
            lock (_cerrojo)
            {
                Borrar(Path.Combine(Path.GetDirectoryName(_rutaCuenta)!, ArchivoCacheMsal));
                Borrar(_rutaCuenta);
                return _estado;
            }
        }
        Cancelar();
        string? fallo = null;
        try
        {
            await _identidad.QuitarAsync(cancelacion);
        }
        catch (ConexionCorreoException error)
        {
            fallo = error.Message;
        }
        lock (_cerrojo)
        {
            Borrar(_rutaCuenta);
            _cuenta = null;
            if (_intento is null) _estado = EstadoCorreo.Desconectado;
            _log.LogInformation("Correo desconectado.");
            if (fallo is not null) throw new ReglaNegocioException(fallo);
            return _estado;
        }
    }

    public async Task<TokenCorreo> TokenAsync(CancellationToken cancelacion)
    {
        EstadoCorreo conectado;
        CuentaCorreo cuenta;
        lock (_cerrojo)
        {
            ExigirConfigurado();
            if (_estado.Estado != EstadoConexionCorreo.Conectado || _cuenta?.IdCuenta is null) throw NoConectado();
            conectado = _estado;
            cuenta = _cuenta;
        }

        string? token;
        try
        {
            token = await _identidad.TokenSilenciosoAsync(cuenta.IdCuenta, cancelacion);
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
        return new TokenCorreo(token, cuenta.Direccion);
    }

    public void Dispose() => Cancelar();

    private void ExigirConfigurado()
    {
        if (!_opciones.Configurado) throw new ReglaNegocioException(MensajeSinConfigurar, CodigosCorreo.SinConfigurar);
    }

    private static ReglaNegocioException NoConectado() => new(MensajeNoConectado, CodigosCorreo.NoConectado);

    private static EstadoCorreo Conectado(CuentaCorreo cuenta) =>
        new(EstadoConexionCorreo.Conectado, Cuenta: cuenta.Direccion, Nombre: cuenta.Nombre);

    /// <summary>Borra <paramref name="ruta"/> si existe; si no se puede, un 409 con un mensaje claro.</summary>
    private void Borrar(string ruta)
    {
        try
        {
            if (File.Exists(ruta)) File.Delete(ruta);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.LogError("No se ha podido borrar {Archivo} del correo ({Tipo}).", Path.GetFileName(ruta), error.GetType().Name);
            throw new ReglaNegocioException(MensajeCuentaNoBorrada);
        }
    }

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

    /// <summary>Escribe <c>cuenta.json</c> entero o nada: el temporal ya en el disco y luego mover.</summary>
    private void GuardarCuenta(CuentaCorreo cuenta)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_rutaCuenta)!);
        var temporal = _rutaCuenta + ".tmp";
        using (var archivo = new FileStream(temporal, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(archivo, cuenta, Json);
            archivo.Flush(flushToDisk: true);
        }
        File.Move(temporal, _rutaCuenta, overwrite: true);
    }
}
