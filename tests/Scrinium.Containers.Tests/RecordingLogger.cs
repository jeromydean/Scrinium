using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Scrinium.Containers.Tests;

/// <summary>A logger that keeps every formatted message, so a test can wait for a log line (a reconnect).</summary>
public sealed class RecordingLogger<T> : ILogger<T>
{
  private readonly ConcurrentQueue<string> _messages = new();

  /// <summary>The messages logged so far, oldest first.</summary>
  public IReadOnlyList<string> Messages => _messages.ToArray();

  /// <summary>True when a logged message starts with <paramref name="prefix"/>.</summary>
  public bool HasLogged(string prefix) => _messages.Any(m => m.StartsWith(prefix, StringComparison.Ordinal));

  public IDisposable? BeginScope<TState>(TState state)
    where TState : notnull => null;

  public bool IsEnabled(LogLevel logLevel) => true;

  public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
  {
    ArgumentNullException.ThrowIfNull(formatter);
    _messages.Enqueue(formatter(state, exception));
  }
}