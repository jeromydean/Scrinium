using Microsoft.Extensions.Logging;

namespace Scrinium.Ingestion.Tests;

/// <summary>A logger that keeps every entry, so a test can check what was logged.</summary>
public sealed class RecordingLogger<T> : ILogger<T>
{
  private readonly Lock _gate = new();
  private readonly List<LogEntry> _entries = new();

  /// <summary>A copy of the entries logged so far.</summary>
  public IReadOnlyList<LogEntry> Entries
  {
    get
    {
      lock (_gate)
      {
        return _entries.ToList();
      }
    }
  }

  public IDisposable? BeginScope<TState>(TState state)
    where TState : notnull => null;

  public bool IsEnabled(LogLevel logLevel) => true;

  public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
  {
    ArgumentNullException.ThrowIfNull(formatter);
    lock (_gate)
    {
      _entries.Add(new LogEntry(logLevel, formatter(state, exception)));
    }
  }
}