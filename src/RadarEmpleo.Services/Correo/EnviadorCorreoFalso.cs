using System.Collections.Concurrent;

namespace RadarEmpleo.Services.Correo;

/// <summary>
/// Enviador sin red, para los tests y las pruebas con <c>Correo:Proveedor=Falso</c>: apunta cada mensaje que se le pide
/// mandar y contesta <see cref="Resultado"/>. Con <see cref="Barrera"/>, no contesta hasta que el test la suelta (para
/// probar el doble clic).
/// </summary>
public sealed class EnviadorCorreoFalso : IEnviadorCorreo
{
    private readonly ConcurrentQueue<(MensajeCorreo Mensaje, string Token)> _llamadas = new();

    /// <summary>Lo que contesta (por defecto, aceptado como un 202).</summary>
    public ResultadoEnvioCorreo Resultado { get; set; } = ResultadoEnvioCorreo.Aceptado(202);

    /// <summary>Si no es null, espera a que termine antes de contestar.</summary>
    public Task? Barrera { get; set; }

    /// <summary>Los mensajes que se le han pedido mandar, en orden.</summary>
    public IReadOnlyList<MensajeCorreo> Mensajes => [.. _llamadas.Select(llamada => llamada.Mensaje)];

    /// <summary>El token con el que se pidió cada uno.</summary>
    public IReadOnlyList<string> Tokens => [.. _llamadas.Select(llamada => llamada.Token)];

    public async Task<ResultadoEnvioCorreo> EnviarAsync(MensajeCorreo mensaje, string tokenAcceso, CancellationToken cancelacion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenAcceso);
        cancelacion.ThrowIfCancellationRequested();
        _llamadas.Enqueue((mensaje, tokenAcceso));
        if (Barrera is { } barrera) await barrera.WaitAsync(cancelacion);
        return Resultado;
    }
}
