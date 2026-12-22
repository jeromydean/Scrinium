namespace Scrinium.Client.Viewing;

/// <summary>
/// Linked paging (UI-19): when a shown, linked document moves by some pages, every other shown,
/// linked document moves by as many, stopping at its own first or last page. So linked documents keep
/// their page offset until one of them reaches an end.
/// </summary>
public static class LinkedPaging
{
  /// <summary>Returns the page another document moves to, or <c>null</c> when it stays where it is.</summary>
  /// <param name="source">The document the user moved (its state after the move).</param>
  /// <param name="delta">How many pages it moved.</param>
  /// <param name="other">Another open document.</param>
  public static int? TargetIndex(LinkedPageState source, int delta, LinkedPageState other)
  {
    if (delta == 0 || !source.IsShown || !source.IsLinked || !other.IsShown || !other.IsLinked || other.PageCount == 0)
    {
      return null;
    }

    int target = Math.Clamp(other.Index + delta, 0, other.PageCount - 1);
    return target == other.Index ? null : target;
  }
}