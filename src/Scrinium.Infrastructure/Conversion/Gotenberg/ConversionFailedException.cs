namespace Scrinium.Infrastructure.Conversion.Gotenberg;

/// <summary>
/// The converter failed in a way that trying again may fix (Gotenberg busy, timed out, or LibreOffice
/// failed on the file). The ingestion stage retries it; after the last attempt the job fails with a generic message.
/// </summary>
public sealed class ConversionFailedException : Exception
{
  /// <summary>Creates the exception with a default message.</summary>
  public ConversionFailedException() : base("The conversion failed.")
  {
  }

  /// <summary>Creates the exception with a message.</summary>
  public ConversionFailedException(string message) : base(message)
  {
  }

  /// <summary>Creates the exception with a message and the cause.</summary>
  public ConversionFailedException(string message, Exception innerException) : base(message, innerException)
  {
  }
}