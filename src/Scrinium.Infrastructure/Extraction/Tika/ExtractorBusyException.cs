namespace Scrinium.Infrastructure.Extraction.Tika;

/// <summary>
/// Tika stayed full: it answered 429 until the client's wait was over (<see cref="TikaRequest.BusyWait"/>). Nothing
/// is wrong with the file or with Tika, so the stage gives the job back for later without using an attempt.
/// </summary>
/// <remarks>
/// It is neither an <see cref="HttpRequestException"/> nor an <see cref="ExtractionFailedException"/> on purpose: their
/// handlers would count an attempt or store the page without its text.
/// </remarks>
public sealed class ExtractorBusyException : Exception
{
  /// <summary>Creates the exception with a default message.</summary>
  public ExtractorBusyException() : base("The extractor is busy.")
  {
  }

  /// <summary>Creates the exception with a message.</summary>
  public ExtractorBusyException(string message) : base(message)
  {
  }

  /// <summary>Creates the exception with a message and the cause.</summary>
  public ExtractorBusyException(string message, Exception innerException) : base(message, innerException)
  {
  }
}