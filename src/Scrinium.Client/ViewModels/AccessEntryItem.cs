using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>One row of the inspector's access list (SEC-1): a person or group, its level and where it comes from.</summary>
public sealed partial class AccessEntryItem : ObservableObject
{
  /// <summary>The tooltip of a remove button that is off because the entry is the last Manage.</summary>
  public const string LastManageTip = "Someone must keep Manage on the document.";

  /// <summary>The tooltip of a remove button that is on.</summary>
  public const string RemoveTip = "Remove this access";

  private readonly Action<AccessEntryItem>? _levelChanged;

  /// <summary>Creates the row.</summary>
  /// <param name="entry">The entry as the API gave it.</param>
  /// <param name="isLastManage">Whether it is the bundle's only Manage entry.</param>
  /// <param name="levelChanged">Called when someone picks another level.</param>
  /// <exception cref="ArgumentNullException"><paramref name="entry"/> is null.</exception>
  public AccessEntryItem(BundleAccessEntry entry, bool isLastManage, Action<AccessEntryItem>? levelChanged = null)
  {
    ArgumentNullException.ThrowIfNull(entry);
    Entry = entry;
    IsLastManage = isLastManage;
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

  /// <summary>Where the entry comes from: "Upload default" for the upload defaults, else empty.</summary>
  public string SourceText => Entry.Source switch
  {
    BundleAccessEntry.UploadDefaultSource => "Upload default",
    BundleAccessEntry.PersonSource => string.Empty,
    _ => "Rule",
  };

  /// <summary><c>true</c> when <see cref="SourceText"/> is not empty.</summary>
  public bool HasSource => SourceText.Length > 0;

  /// <summary>Whether it is the bundle's only Manage entry: it can't be removed.</summary>
  public bool IsLastManage { get; }

  /// <summary><c>true</c> unless <see cref="IsLastManage"/>.</summary>
  public bool CanRemove => !IsLastManage;

  /// <summary>The remove button's tooltip.</summary>
  public string RemoveToolTip => IsLastManage ? LastManageTip : RemoveTip;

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