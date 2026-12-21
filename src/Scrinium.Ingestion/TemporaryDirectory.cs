using Microsoft.Extensions.Logging;

namespace Scrinium.Ingestion;

/// <summary>A new directory under the system's temporary folder, deleted with everything in it on dispose.</summary>
internal sealed partial class TemporaryDirectory : IDisposable
{
  private const string Prefix = "scrinium-render-";

  private readonly ILogger _logger;
  private bool _disposed;

  private TemporaryDirectory(string path, ILogger logger)
  {
    Path = path;
    _logger = logger;
  }

  /// <summary>The directory's full path.</summary>
  public string Path { get; }

  /// <summary>Creates a new, empty, uniquely named directory.</summary>
  public static TemporaryDirectory Create(ILogger logger) => new(Directory.CreateTempSubdirectory(Prefix).FullName, logger);

  /// <inheritdoc />
  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    _disposed = true;
    try
    {
      Directory.Delete(Path, recursive: true);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      LogDeleteFailed(_logger, ex, Path);
    }
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete the render directory {Path}")]
  private static partial void LogDeleteFailed(ILogger logger, Exception exception, string path);
}