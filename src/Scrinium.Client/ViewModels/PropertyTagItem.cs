using System.Globalization;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>A tag chip in the inspector's Classification section (POC-5).</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">The tag's name.</param>
/// <param name="Swatch">The tag's colours.</param>
/// <param name="CanRemove">Whether the user may remove it (shows the ✕).</param>
/// <param name="Archived"><c>true</c> for an archived tag.</param>
/// <param name="IsAccess"><c>true</c> for an Access tag (POC-5b): a shield, and a "what changes" notice before adding or removing it.</param>
/// <param name="AccessTip">The shield's tooltip with the grants, or <c>null</c> for "Access tag".</param>
public sealed record PropertyTagItem(Guid Id, string Name, TagSwatch Swatch, bool CanRemove, bool Archived = false, bool IsAccess = false, string? AccessTip = null)
{
  /// <summary>The chip as a search filter chip (a click opens Search filtered by the tag).</summary>
  public TagChipItem Chip => new(Id, Name, Swatch, IsAccess, AccessTip);

  /// <summary>The chip's tooltip: the grants for an Access tag, else what a click does.</summary>
  public string ToolTip => Chip.ToolTip;

  /// <summary>The tag as the pickers and the API client know it.</summary>
  public Api.TagSummary Summary => new(Id, Name, Swatch.Name, null, Archived, IsAccess ? Api.TagKinds.Access : Api.TagKinds.Tag);

  /// <summary>The text shown: the name, with " (archived)" for an archived tag.</summary>
  public string Label => Archived ? string.Format(CultureInfo.InvariantCulture, "{0} (archived)", Name) : Name;

  /// <summary>The ✕'s screen reader label, e.g. "Remove tag Finance".</summary>
  public string RemoveName => string.Format(CultureInfo.InvariantCulture, "Remove tag {0}", Name);
}