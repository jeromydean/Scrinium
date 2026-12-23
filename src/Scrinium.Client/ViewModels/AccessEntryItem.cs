using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One row of the inspector's access list (SEC-1): a person or group, its level and where it comes from. Since
/// POC-5b a principal may have several rows, one per source: a tag grant row is read-only ("from tag Coding"), a
/// hand-off row can only be removed, and the first row of a principal with several shows its effective level.
/// </summary>
public sealed partial class AccessEntryItem : ObservableObject
{
  /// <summary>The tooltip of a remove button that is off because the entry is the last Manage.</summary>
  public const string LastManageTip = "Someone must keep Manage on the document.";

  /// <summary>The tooltip of a remove button that is on.</summary>
  public const string RemoveTip = "Remove this access";

  /// <summary>The tooltip of a tag grant row: its access goes only with the tag (POC-5b, choice 8).</summary>
  public const string FromTagTip = "Remove the tag to take this back";

  private readonly Action<AccessEntryItem>? _levelChanged;

  /// <summary>Creates the row.</summary>
  /// <param name="entry">The entry as the API gave it.</param>
  /// <param name="isLastManage">Whether it is the bundle's only Manage entry.</param>
  /// <param name="levelChanged">Called when someone picks another level.</param>
  /// <param name="effectiveLevel">For the first row of a principal with several rows, its effective level (the highest); else <c>null</c>.</param>
  /// <exception cref="ArgumentNullException"><paramref name="entry"/> is null.</exception>
  public AccessEntryItem(BundleAccessEntry entry, bool isLastManage, Action<AccessEntryItem>? levelChanged = null, string? effectiveLevel = null)
  {
    ArgumentNullException.ThrowIfNull(entry);
    Entry = entry;
    IsLastManage = isLastManage;
    EffectiveLevel = effectiveLevel;
    LevelIndex = Math.Max(0, AccessLevelsIndex(entry.Level));
    _levelChanged = levelChanged;
  }

  /// <summary>The entry as the API gave it.</summary>
  public BundleAccessEntry Entry { get; }

  /// <summary>The person or group.</summary>
  public Guid PrincipalId => Entry.PrincipalId;

  /// <summary>Its name.</summary>
  public string DisplayName => Entry.DisplayName;

  /// <summary>"Person" or "Group".</summary>
  public string KindText => Entry.Kind == BundleAccessEntry.GroupKind ? "Group" : "Person";

  /// <summary>
  /// Where the entry comes from: "Upload default", "from tag Coding" (the shield shows before the name), "kept
  /// after hand-off from Coding", or empty for a person's entry.
  /// </summary>
  public string SourceText => Entry.Source switch
  {
    BundleAccessEntry.UploadDefaultSource => "Upload default",
    BundleAccessEntry.PersonSource => string.Empty,
    BundleAccessEntry.TagGrantSource => string.Concat("from tag ", TagName),
    BundleAccessEntry.TagHandOffSource => string.Concat("kept after hand-off from ", TagName),
    _ => "Rule",
  };

  /// <summary><c>true</c> when <see cref="SourceText"/> is not empty.</summary>
  public bool HasSource => SourceText.Length > 0;

  /// <summary><c>true</c> for a row an Access tag grants (POC-5b): greyed out, read-only, with the shield.</summary>
  public bool IsFromTag => Entry.Source == BundleAccessEntry.TagGrantSource;

  /// <summary><c>true</c> for the Read an Access tag left after it was removed (POC-5b): removable like a person's entry.</summary>
  public bool IsHandOff => Entry.Source == BundleAccessEntry.TagHandOffSource;

  /// <summary>Whether the level can be picked here: only for a person's or upload default's row.</summary>
  public bool IsLevelEditable => Entry.IsDirect && Entry.Editable;

  /// <summary>The row's tooltip: <see cref="FromTagTip"/> for a tag grant row, else <c>null</c>.</summary>
  public string? RowToolTip => IsFromTag ? FromTagTip : null;

  /// <summary>Whether it is the bundle's only Manage entry: it can't be removed.</summary>
  public bool IsLastManage { get; }

  /// <summary>Whether the row can be removed: not the last Manage, and not a tag grant row.</summary>
  public bool CanRemove => !IsLastManage && Entry.Editable && !IsFromTag;

  /// <summary>The remove button's tooltip.</summary>
  public string RemoveToolTip => IsFromTag ? FromTagTip : IsLastManage ? LastManageTip : RemoveTip;

  /// <summary>For the first row of a principal with several rows, its effective level; else <c>null</c>.</summary>
  public string? EffectiveLevel { get; }

  /// <summary>"Effective: Write" on the first row of a principal with several rows, else <c>null</c>.</summary>
  public string? EffectiveLevelText => EffectiveLevel is null ? null : string.Concat("Effective: ", Metadata.AccessTagText.LevelName(EffectiveLevel));

  /// <summary><c>true</c> when <see cref="EffectiveLevelText"/> shows.</summary>
  public bool HasEffectiveLevel => EffectiveLevel is not null;

  private string TagName => Entry.TagName ?? "a removed tag";

  /// <summary>The level's position in <see cref="AccessLevels.All"/> (0 Read … 3 Manage); the level picker binds to it.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(Level))]
  public partial int LevelIndex { get; set; }

  /// <summary>The level as the API names it.</summary>
  public string Level => AccessLevels.All[Math.Clamp(LevelIndex, 0, AccessLevels.All.Count - 1)];

  partial void OnLevelIndexChanged(int value) => _levelChanged?.Invoke(this);

  private static int AccessLevelsIndex(string level)
  {
    for (int i = 0; i < AccessLevels.All.Count; i++)
    {
      if (string.Equals(AccessLevels.All[i], level, StringComparison.OrdinalIgnoreCase))
      {
        return i;
      }
    }

    return -1;
  }
}