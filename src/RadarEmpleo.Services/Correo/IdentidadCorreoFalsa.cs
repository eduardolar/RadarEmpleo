namespace RadarEmpleo.Services.Correo;

/// <summary>
/// Microsoft de mentira para los tests y las pruebas con <c>Correo:Proveedor=Falso</c>: nunca sale a la red. Da siempre
/// el código <see cref="CodigoFijo"/>; conecta al momento o, con <see cref="EsperarConfirmacion"/>, cuando el test llama
/// a <see cref="Confirmar"/> o <see cref="Fallar"/>. El token se puede caducar (<see cref="Caducada"/>) o dejar sin
/// respuesta (<see cref="SinRespuesta"/>).
/// </summary>
public sealed class IdentidadCorreoFalsa(IClock reloj) : IIdentidadCorreo
{
    public const string CodigoFijo = "ABCD-1234";
    public const string UrlFija = "https://microsoft.com/link";
    public const string TokenFijo = "token-falso-de-prueba";
    public static readonly TimeSpan Validez = TimeSpan.FromMinutes(15);

    private readonly Lock _cerrojo = new();
    private TaskCompletionSource<string?>? _confirmacion;
    private readonly HashSet<string> _cuentas = [];
    private readonly List<string> _pedidosToken = [];

    /// <summary>La cuenta que queda conectada.</summary>
    public CuentaCorreo Cuenta { get; set; } = new("persona.ejemplo@outlook.example", "Persona Ejemplo", "id-persona-ejemplo");

    /// <summary>Con true, tras dar el código espera a <see cref="Confirmar"/> o <see cref="Fallar"/>.</summary>
    public bool EsperarConfirmacion { get; set; }

    /// <summary>Si no es null, tras dar el código la conexión falla con este mensaje.</summary>
    public string? FalloAlConectar { get; set; }

    /// <summary>Se llama con el token ya en la caché, justo antes de devolver la cuenta (como el <c>GET /me</c> de verdad).</summary>
    public Action? AlTenerToken { get; set; }

    /// <summary>Con true, el token ha caducado: hay que volver a conectar.</summary>
    public bool Caducada { get; set; }

    /// <summary>Con true, pedir el token falla como si Microsoft no contestara.</summary>
    public bool SinRespuesta { get; set; }

    /// <summary>Cuántas veces se ha empezado el flujo del código.</summary>
    public int Conexiones { get; private set; }

    /// <summary>Cuántas veces se ha quitado la cuenta.</summary>
    public int Quitadas { get; private set; }

    /// <summary>Las cuentas para las que se ha pedido un token, en orden.</summary>
    public IReadOnlyList<string> PedidosToken
    {
        get { lock (_cerrojo) return [.. _pedidosToken]; }
    }

    /// <summary>¿Está esperando a <see cref="Confirmar"/>?</summary>
    public bool Esperando
    {
        get { lock (_cerrojo) return _confirmacion is not null; }
    }

    public async Task<CuentaCorreo> ConectarAsync(Func<CodigoDispositivo, Task> alTenerCodigo, CancellationToken cancelacion)
    {
        TaskCompletionSource<string?>? confirmacion = null;
        lock (_cerrojo)
        {
            Conexiones++;
            if (EsperarConfirmacion) _confirmacion = confirmacion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        await alTenerCodigo(new CodigoDispositivo(CodigoFijo, UrlFija, new DateTimeOffset(reloj.AhoraUtc, TimeSpan.Zero) + Validez));
        var fallo = FalloAlConectar;
        if (confirmacion is not null)
        {
            try
            {
                fallo = await confirmacion.Task.WaitAsync(cancelacion);
            }
            finally
            {
                lock (_cerrojo) _confirmacion = null;
            }
        }
        cancelacion.ThrowIfCancellationRequested();
        if (fallo is not null) throw new ConexionCorreoException(fallo);
        // Como la de verdad: al conectar bien, en la caché solo queda la cuenta conectada.
        lock (_cerrojo)
        {
            _cuentas.Clear();
            _cuentas.Add(Cuenta.IdCuenta!);
        }
        AlTenerToken?.Invoke();
        return Cuenta;
    }

    /// <summary>Eduardo ha escrito el código y ha aceptado.</summary>
    public void Confirmar() => Responder(null);

    /// <summary>La conexión acaba mal con <paramref name="motivo"/>.</summary>
    public void Fallar(string motivo) => Responder(motivo);

    private void Responder(string? fallo)
    {
        lock (_cerrojo)
        {
            if (_confirmacion is null) throw new InvalidOperationException("La identidad falsa no está esperando ningún código.");
            _confirmacion.TrySetResult(fallo);
        }
    }

    public Task<string?> TokenSilenciosoAsync(string idCuenta, CancellationToken cancelacion)
    {
        cancelacion.ThrowIfCancellationRequested();
        if (SinRespuesta) throw new ConexionCorreoException("Microsoft no ha contestado (falso).");
        lock (_cerrojo)
        {
            _pedidosToken.Add(idCuenta);
            return Task.FromResult(_cuentas.Contains(idCuenta) && !Caducada ? TokenFijo : null);
        }
    }

    public Task QuitarAsync(CancellationToken cancelacion)
    {
        lock (_cerrojo)
        {
            Quitadas++;
            _cuentas.Clear();
        }
        return Task.CompletedTask;
    }

    /// <summary>Como si ya hubiera en la caché la cuenta <paramref name="idCuenta"/> (por defecto, la de <see cref="Cuenta"/>).</summary>
    public void ConCuentaGuardada(string? idCuenta = null)
    {
        lock (_cerrojo) _cuentas.Add(idCuenta ?? Cuenta.IdCuenta!);
    }
}
