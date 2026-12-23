namespace Scrinium.Core.Ingestion;

/// <summary>
/// The type or tags given with an upload were refused before anything was stored (POC-5): an unknown or archived
/// entry, properties sent while appending to a document (<see cref="Forbidden"/> <c>false</c>, a 400), or a tag
/// <see cref="Metadata.TagChangePolicy"/> refuses (<see cref="Forbidden"/> <c>true</c>, a 403). The message is shown
/// to the uploader.
/// </summary>
public sealed class UploadPropertiesRejectedException : Exception
{
  /// <summary>Creates the exception with a default message.</summary>
  public UploadPropertiesRejectedException() : base("The document type or tags were refused.")
  {
  }

  /// <summary>Creates the exception with a message for the uploader.</summary>
  public UploadPropertiesRejectedException(string message) : base(message)
  {
  }

  /// <summary>Creates the exception with a message for the uploader and the cause.</summary>
  public UploadPropertiesRejectedException(string message, Exception innerException) : base(message, innerException)
  {
  }

  /// <summary>Creates the exception with a message for the uploader, saying whether it is a refusal by policy.</summary>
  public UploadPropertiesRejectedException(string message, bool forbidden) : base(message)
  {
    Forbidden = forbidden;
  }

  /// <summary><c>true</c> when <see cref="Metadata.TagChangePolicy"/> refused a tag (a 403); else the values were invalid (a 400).</summary>
  public bool Forbidden { get; }
}