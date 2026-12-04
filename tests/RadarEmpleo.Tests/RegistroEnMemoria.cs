using Microsoft.Extensions.Logging;

namespace RadarEmpleo.Tests;

/// <summary>
/// Log que guarda los mensajes de nivel Information o más, con la excepción si la hubiera (su mensaje suele llevar la
/// ruta, y eso tampoco va al log): sirve para comprobar que no se escriben rutas.
/// </summary>
public sealed class RegistroEnMemoria<T> : ILogger<T>
{
    public List<string> Mensajes { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (logLevel < LogLevel.Information) return;
        lock (Mensajes) Mensajes.Add(exception is null ? formatter(state, exception) : $"{formatter(state, exception)} {exception}");
    }
}
