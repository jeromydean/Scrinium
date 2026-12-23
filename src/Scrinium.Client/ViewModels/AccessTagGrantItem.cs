using CommunityToolkit.Mvvm.ComponentModel;

namespace Scrinium.Client.ViewModels;

/// <summary>A grant being edited in the Access tag side panel (POC-5b): a group, Read or Write, and "keep Read after hand-off".</summary>
public sealed partial class AccessTagGrantItem : ObservableObject
{
  /// <summary>The levels a grant may have, as the panel shows them.</summary>
  public static IReadOnlyList<string> Levels { get; } = ["Read", "Write"];

  /// <exception cref="ArgumentException"><paramref name="groupName"/> is blank.</exception>
  public AccessTagGrantItem(Guid groupId, string groupName, string level, bool keepReadAfterHandOff)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(groupName);
    GroupId = groupId;
    GroupName = groupName;
    Level = AccessTagRow.LevelText(level);
    KeepReadAfterHandOff = keepReadAfterHandOff;
  }

  /// <summary>The group.</summary>
  public Guid GroupId { get; }

  /// <summary>Its name.</summary>
  public string GroupName { get; }

  /// <summary>"Read" or "Write".</summary>
  [ObservableProperty]
  public partial string Level { get; set; }

  /// <summary>Whether removing the tag leaves the group Read.</summary>
  [ObservableProperty]
  public partial bool KeepReadAfterHandOff { get; set; }

  /// <summary>The level's JSON name.</summary>
  public string LevelName => string.Equals(Level, "Write", StringComparison.Ordinal) ? "write" : "read";
}
