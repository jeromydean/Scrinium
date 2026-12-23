using System.Globalization;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>One row of Settings → Access tags (POC-5b).</summary>
/// <param name="Entry">The tag as the server sent it.</param>
/// <param name="Swatch">Its colours.</param>
/// <param name="CreatedText">Who created it and when, e.g. "admin · 23 Dec 2026".</param>
public sealed record AccessTagRow(AdminAccessTag Entry, TagSwatch Swatch, string CreatedText)
{
  /// <summary>What a delegation list shows when it is empty.</summary>
  public const string OnlyManageText = "Only people with Manage";

  /// <summary>The tag's name.</summary>
  public string Name => Entry.Name;

  /// <summary>The grants, one per line, e.g. "Coding · Write · keeps Read".</summary>
  public string GrantsText => string.Join(Environment.NewLine, Entry.Grants.Select(GrantText));

  /// <summary>The groups that may add it, or <see cref="OnlyManageText"/>.</summary>
  public string AddedByText => GroupsText(Entry.AddedBy);

  /// <summary>The groups that may remove it, or <see cref="OnlyManageText"/>.</summary>
  public string RemovedByText => GroupsText(Entry.RemovedBy);

  /// <summary>How many documents carry it.</summary>
  public string DocumentsText => MetadataListRow.DocumentsCount(Entry.Documents);

  /// <summary><c>true</c> while the background re-apply still has documents to bring in line.</summary>
  public bool IsUpdating => Entry.PendingDocuments > 0;

  /// <summary>e.g. "Updating 12".</summary>
  public string UpdatingText => string.Format(CultureInfo.InvariantCulture, "Updating {0:N0}", Entry.PendingDocuments);

  /// <summary><c>true</c> when archived.</summary>
  public bool IsArchived => Entry.Archived;

  /// <summary>The accessible name of the row's button.</summary>
  public string AccessibleName => string.Concat("Edit Access tag ", Entry.Name, ", ", DocumentsText, Entry.Archived ? ", archived" : string.Empty);

  /// <summary>Returns a grant's text, e.g. "Coding · Write · keeps Read".</summary>
  public static string GrantText(AccessTagGrant grant)
  {
    ArgumentNullException.ThrowIfNull(grant);
    string text = string.Concat(grant.GroupName, " · ", LevelText(grant.Level));
    return grant.KeepReadAfterHandOff ? text + " · keeps Read" : text;
  }

  /// <summary>Returns "Read" or "Write" for a level's JSON name.</summary>
  public static string LevelText(string? level) => string.Equals(level, "write", StringComparison.OrdinalIgnoreCase) ? "Write" : "Read";

  private static string GroupsText(IReadOnlyList<GroupRef> groups) => groups.Count == 0 ? OnlyManageText : string.Join(", ", groups.Select(g => g.Name));
}
