using Scrinium.Client.Metadata;

namespace Scrinium.Client.Processing;

/// <summary>The document type and tags an upload was given from the "These uploads get" strip (POC-5), for its row and timeline.</summary>
/// <param name="TypeName">The type's name, or <c>null</c> for none.</param>
/// <param name="Tags">The tags, by name.</param>
public sealed record UploadGiven(string? TypeName, IReadOnlyList<TagChipItem> Tags)
{
  /// <summary>Neither a type nor a tag.</summary>
  public static UploadGiven None { get; } = new(null, []);

  /// <summary><c>true</c> when neither a type nor a tag was given.</summary>
  public bool IsEmpty => TypeName is null && Tags.Count == 0;

  /// <summary><c>true</c> when a type was given.</summary>
  public bool HasType => TypeName is not null;

  /// <summary>"Invoice · Finance, Urgent", "Invoice", "Finance" or empty: one line for screen readers and tooltips.</summary>
  public string Text => string.Join(" · ", new[] { TypeName, Tags.Count == 0 ? null : string.Join(", ", Tags.Select(t => t.Name)) }.Where(p => p is not null));
}