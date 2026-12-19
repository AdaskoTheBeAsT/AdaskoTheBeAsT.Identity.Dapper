using Microsoft.Extensions.Logging;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.IntegrationTest.Fixtures;

public sealed class CapturingCleanupLogger<T> : ILogger<T>, IDisposable
{
    private readonly SemaphoreSlim _warningSignal = new(0, 1);

    public Exception? LastWarningException { get; private set; }

    public int WarningCount { get; private set; }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (logLevel == LogLevel.Warning)
        {
            LastWarningException = exception;
            WarningCount++;
            if (_warningSignal.CurrentCount == 0)
            {
                _warningSignal.Release();
            }
        }
    }

    public Task<bool> WaitForWarningAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken) =>
        _warningSignal.WaitAsync(timeout, cancellationToken);

    public void Dispose() => _warningSignal.Dispose();
}
