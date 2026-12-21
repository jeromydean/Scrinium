namespace Scrinium.Core.Ingestion;

/// <summary>
/// The file can't be processed, and trying again won't help (no pages, corrupt, password-protected).
/// The job fails at once, and the message is shown to the uploader, so it must not hold internal details.
/// </summary>
public sealed class IngestionRejectedException : Exception
{
  /// <summary>Creates the exception with a default message.</summary>
  public IngestionRejectedException() : base("The file could not be processed.")
  {
  }

  /// <summary>Creates the exception with a message for the uploader.</summary>
  public IngestionRejectedException(string message) : base(message)
  {
  }

  /// <summary>Creates the exception with a message for the uploader and the cause.</summary>
  public IngestionRejectedException(string message, Exception innerException) : base(message, innerException)
  {
  }
}