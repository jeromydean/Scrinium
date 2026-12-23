using System.Globalization;

namespace Scrinium.Client.Metadata;

/// <summary>A tag chip shown on a result row, the preview or the inspector (POC-5); clicking it filters search by the tag.</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">The tag's name.</param>
/// <param name="Swatch">The tag's colours.</param>
public sealed record TagChipItem(Guid Id, string Name, TagSwatch Swatch)
{
  /// <summary>The screen reader label, e.g. "Filter by tag Finance".</summary>
  public string FilterName => string.Format(CultureInfo.InvariantCulture, "Filter by tag {0}", Name);
}