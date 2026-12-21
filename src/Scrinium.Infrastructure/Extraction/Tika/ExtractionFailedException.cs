namespace Scrinium.Infrastructure.Extraction.Tika;

/// <summary>
/// Tika refused a request with a client error other than 422 (e.g. 415): trying the same request again won't
/// help. The Extract stage stores the file without metadata or page text and logs a warning. A 5xx, a timeout or
/// a refused connection is an <see cref="HttpRequestException"/> or a timeout instead, which the stage retries.
/// </summary>
public sealed class ExtractionFailedException : Exception
{
  /// <summary>Creates the exception with a default message.</summary>
  public ExtractionFailedException() : base("The extraction failed.")
  {
  }

  /// <summary>Creates the exception with a message.</summary>
  public ExtractionFailedException(string message) : base(message)
  {
  }

  /// <summary>Creates the exception with a message and the cause.</summary>
  public ExtractionFailedException(string message, Exception innerException) : base(message, innerException)
  {
  }
}