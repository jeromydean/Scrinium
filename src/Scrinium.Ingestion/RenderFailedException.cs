namespace Scrinium.Ingestion;

/// <summary>
/// The <c>render</c> process failed in a way that trying again may fix (a crash, an unknown exit code,
/// a timeout, or output that can't be read). The stage is retried, unlike an
/// <see cref="Core.Ingestion.IngestionRejectedException"/>.
/// </summary>
public sealed class RenderFailedException : Exception
{
  /// <summary>Creates the exception with a default message.</summary>
  public RenderFailedException() : base("The renderer failed.")
  {
  }

  /// <summary>Creates the exception with a message.</summary>
  public RenderFailedException(string message) : base(message)
  {
  }

  /// <summary>Creates the exception with a message and the cause.</summary>
  public RenderFailedException(string message, Exception innerException) : base(message, innerException)
  {
  }
}