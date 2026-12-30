using System.Globalization;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Metadata;

/// <summary>A tag chip shown on a result row, the preview or the inspector (POC-5); clicking it filters search by the tag.</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">The tag's name.</param>
/// <param name="Swatch">The tag's colours.</param>
/// <param name="IsAccess"><c>true</c> for an Access tag (POC-5b): the chip shows a shield.</param>
/// <param name="AccessTip">The shield's tooltip with the tag's grants (<see cref="AccessTagText.Tip"/>), or <c>null</c> for "Access tag".</param>
public sealed record TagChipItem(Guid Id, string Name, TagSwatch Swatch, bool IsAccess = false, string? AccessTip = null)
{
  /// <summary>What a click on the chip filters by.</summary>
  public FilterLink Link => FilterLink.ForTag(Id, Name, Swatch.Name);

  /// <summary>The screen reader label, e.g. "Filter by tag Finance", or "Filter by Access tag Coding".</summary>
  public string FilterName => string.Format(CultureInfo.InvariantCulture, IsAccess ? "Filter by Access tag {0}" : "Filter by tag {0}", Name);

  /// <summary>The chip's tooltip: the grants for an Access tag, else <see cref="FilterName"/>.</summary>
  public string ToolTip => IsAccess ? AccessTip ?? AccessTagText.ShieldName : FilterName;
}