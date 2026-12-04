using System.Text.Json;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Correo;

/// <summary>
/// La máquina de estados de la conexión del correo (apartado 2.3 del plan de la F9). Lo que habla con Microsoft es
/// <see cref="IIdentidadCorreo"/>; aquí solo se decide el estado, que se recuerda entre arranques con
/// <c>cuenta.json</c> (dirección, nombre e id de la cuenta en MSAL, nunca el token; sin el id si ha caducado) junto a la
/// caché del token. Nunca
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

    /// <summary>
    /// La conexión que está en <see cref="_estado"/>: sube cada vez que se conecta una cuenta (aunque sea la misma). Va en
    /// cada <see cref="TokenCorreo"/>, y un token de una conexión anterior nunca caduca la actual.
    /// </summary>
    private long _sesion;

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
            // Un cuenta.json sin el id de MSAL (de antes, o caducado: GuardarCaducada) no dice qué cuenta de la caché usar:
            // hay que volver a conectar.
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
                // La cuenta de antes (caducada o con error) deja de valer: si este intento se cancela, al reiniciar no
                // debe salir «Conectado» con una cuenta cuyo token ya no está.
                Borrar(_rutaCuenta);
                _cuenta = null;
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
        bool obsoleto, quitar;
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
                if (final.Estado == EstadoConexionCorreo.Conectado) _sesion++;
                _estado = final;
                _intento = null;
            }
            // Un token sin cuenta.json (cancelado cuando MSAL quizá ya lo había guardado, o sin poder apuntar la cuenta)
            // no lo podría borrar nadie: se quita. Nunca si otro intento está en marcha o ya ha conectado.
            quitar = obsoleto ? _intento is null && _estado.Estado != EstadoConexionCorreo.Conectado
                : cuenta is not null && final.Estado != EstadoConexionCorreo.Conectado;
        }
        if (!obsoleto) intento.Codigo.TrySetResult(final);
        if (quitar) await QuitarSinFallarAsync();
    }

    private async Task QuitarSinFallarAsync()
    {
        try
        {
            await _identidad.QuitarAsync(CancellationToken.None);
        }
        catch (Exception error)
        {
            // En segundo plano: que no se pierda en una tarea sin observar.
            _log.LogWarning("No se ha podido quitar el token suelto de un intento de conexión ({Tipo}).", error.GetType().Name);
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
        long sesion;
        CuentaCorreo cuenta;
        lock (_cerrojo)
        {
            ExigirConfigurado();
            if (_estado.Estado != EstadoConexionCorreo.Conectado || _cuenta?.IdCuenta is null) throw NoConectado();
            sesion = _sesion;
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
            if (CaducarSesion(sesion)) _log.LogInformation("El permiso del correo ha caducado.");
            throw NoConectado();
        }
        return new TokenCorreo(token, cuenta.Direccion, sesion);
    }

    public void Caducar(TokenCorreo token)
    {
        if (CaducarSesion(token.Sesion)) _log.LogInformation("Outlook no ha aceptado el permiso del correo: hay que volver a conectarlo.");
    }

    /// <summary>
    /// Pasa a Caducado si la conexión <paramref name="sesion"/> sigue siendo la conectada; si se ha desconectado o vuelto a
    /// conectar entre medias (aunque sea con la misma cuenta), no toca nada. Devuelve si la ha caducado.
    /// </summary>
    private bool CaducarSesion(long sesion)
    {
        lock (_cerrojo)
        {
            if (_estado.Estado != EstadoConexionCorreo.Conectado || _sesion != sesion) return false;
            _estado = _estado with { Estado = EstadoConexionCorreo.Caducado, Motivo = MotivoCaducado };
            GuardarCaducada();
            return true;
        }
    }

    /// <summary>
    /// Apunta en <c>cuenta.json</c> la cuenta sin su id de MSAL: así, al reiniciar, sale Caducado (como en el constructor)
    /// y no «Conectado» hasta el siguiente 401. Solo si el archivo sigue apuntando esta cuenta (el mismo id de MSAL): otra
    /// API con la misma carpeta puede haber conectado otra entre medias, y esa no se pisa. Si no se puede escribir, solo
    /// lo dice el log: en memoria ya está Caducado.
    /// </summary>
    private void GuardarCaducada()
    {
        if (_cuenta?.IdCuenta is null) return;
        if (LeerCuenta()?.IdCuenta != _cuenta.IdCuenta)
        {
            _log.LogInformation("No se apunta en {Archivo} que el correo ha caducado: ya apunta otra conexión.", ArchivoCuenta);
            return;
        }
        try
        {
            GuardarCuenta(_cuenta with { IdCuenta = null });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning("No se ha podido apuntar en {Archivo} que el correo ha caducado ({Tipo}).", ArchivoCuenta, error.GetType().Name);
        }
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
