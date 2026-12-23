namespace Scrinium.Client.ViewModels;

/// <summary>One cell of the routing map grid (POC-5b), shown as icons with text, never colour alone.</summary>
/// <param name="TagName">The column's tag.</param>
/// <param name="Adds">The group may add the tag.</param>
/// <param name="Removes">The group may remove the tag.</param>
/// <param name="Gets">"Read", "Write" or <c>null</c>.</param>
/// <param name="KeepsRead">The group keeps Read after hand-off.</param>
public sealed record RoutingMapCellItem(string TagName, bool Adds, bool Removes, string? Gets, bool KeepsRead)
{
  /// <summary><c>true</c> when the group gets a level.</summary>
  public bool HasGets => Gets is not null;

  /// <summary>e.g. "gets Write".</summary>
  public string GetsText => Gets is null ? string.Empty : KeepsRead ? "gets " + Gets + ", keeps Read" : "gets " + Gets;

  /// <summary><c>true</c> when the group appears for this tag at all.</summary>
  public bool IsEmpty => !Adds && !Removes && Gets is null;

  /// <summary>The cell's text for screen readers, e.g. "Coding: adds, gets Write".</summary>
  public string AccessibleName
  {
    get
    {
      List<string> parts = [];
      if (Adds)
      {
        parts.Add("adds");
      }

      if (Removes)
      {
        parts.Add("removes");
      }

      if (Gets is not null)
      {
        parts.Add(GetsText);
      }

      return string.Concat(TagName, ": ", parts.Count == 0 ? "nothing" : string.Join(", ", parts));
    }
  }
}
