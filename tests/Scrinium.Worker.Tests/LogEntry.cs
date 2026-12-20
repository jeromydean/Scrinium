using Microsoft.Extensions.Logging;

namespace Scrinium.Worker.Tests;

/// <summary>One entry a <see cref="RecordingLogger{T}"/> kept.</summary>
public sealed record LogEntry(LogLevel Level, string Message);