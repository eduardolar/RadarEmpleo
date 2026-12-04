namespace RadarEmpleo.Services.Correo;

/// <summary>
/// Un solo «Enviar correo» a la vez en todo el proceso (singleton): un doble clic o dos pestañas esperan su turno y, al
/// entrar, ven que el correo ya ha salido o se está enviando, así que no se manda dos veces.
/// </summary>
public sealed class GuardiaEnvios : IDisposable
{
    private readonly SemaphoreSlim _turno = new(1, 1);
    private int _esperando;

    /// <summary>Cuántos esperan su turno ahora mismo (sin contar el que lo tiene).</summary>
    public int Esperando => Volatile.Read(ref _esperando);

    /// <summary>Espera su turno; al soltar lo que devuelve, pasa el siguiente.</summary>
    public async Task<IDisposable> EntrarAsync(CancellationToken cancelacion)
    {
        if (_turno.Wait(0)) return new Turno(_turno);
        Interlocked.Increment(ref _esperando);
        try
        {
            await _turno.WaitAsync(cancelacion);
        }
        finally
        {
            Interlocked.Decrement(ref _esperando);
        }
        return new Turno(_turno);
    }

    public void Dispose() => _turno.Dispose();

    private sealed class Turno(SemaphoreSlim turno) : IDisposable
    {
        private int _soltado;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _soltado, 1) == 0) turno.Release();
        }
    }
}
