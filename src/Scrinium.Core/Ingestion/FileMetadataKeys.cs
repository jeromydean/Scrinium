namespace Scrinium.Core.Ingestion;

/// <summary>
/// The well-known source-file metadata keys. Search maps these to typed fields; every other key is
/// free and only searchable through the catch-all field. Dates are ISO 8601 UTC strings
/// (<see cref="DateFormat"/>).
/// </summary>
public static class FileMetadataKeys
{
  /// <summary>The document's title.</summary>
  public const string Title = "title";

  /// <summary>The document's author.</summary>
  public const string Author = "author";

  /// <summary>The document's subject.</summary>
  public const string Subject = "subject";

  /// <summary>A keyword; this key may repeat.</summary>
  public const string Keyword = "keyword";

  /// <summary>When the document was created (see <see cref="DateFormat"/>).</summary>
  public const string Created = "created";

  /// <summary>When the document was last modified (see <see cref="DateFormat"/>).</summary>
  public const string Modified = "modified";

  /// <summary>The application that created the document.</summary>
  public const string CreatorApp = "creator_app";

  /// <summary>The format of date values: ISO 8601 in UTC, to the second.</summary>
  public const string DateFormat = "yyyy-MM-ddTHH:mm:ssZ";
}