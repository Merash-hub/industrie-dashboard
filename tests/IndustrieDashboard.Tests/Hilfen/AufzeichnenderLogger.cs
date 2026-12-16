using Microsoft.Extensions.Logging;

namespace IndustrieDashboard.Tests.Hilfen;

/// <summary>Merkt sich Log-Meldungen je Stufe, damit Tests Warnungen/Fehler prüfen können.</summary>
public sealed class AufzeichnenderLogger<T> : ILogger<T>
{
    public List<(LogLevel Stufe, string Text)> Meldungen { get; } = new();

    public IEnumerable<string> Warnungen => Meldungen.Where(m => m.Stufe == LogLevel.Warning).Select(m => m.Text);

    public IEnumerable<string> Fehler => Meldungen.Where(m => m.Stufe == LogLevel.Error).Select(m => m.Text);

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Meldungen.Add((logLevel, formatter(state, exception)));

    private sealed class NullScope : IDisposable
    {
        public static readonly NullScope Instance = new();

        public void Dispose()
        {
        }
    }
}
