using System.Globalization;
using Scrinium.Client.Api;

namespace Scrinium.Client.Status;

/// <summary>The status bar's words for the search index (UI-29). English, like the rest of the app.</summary>
public static class IndexStatusText
{
  /// <summary>Shown when every change has reached the index.</summary>
  public const string UpToDate = "Search index up to date";

  /// <summary>Shown while the index's mapping is out of date (ADMIN-1), before any count.</summary>
  public const string NeedsRebuild = "Search index needs a rebuild; new changes wait";

  /// <summary>Returns what to show for <paramref name="status"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="status"/> is null.</exception>
  public static (IndexStatusKind Kind, string Text) For(IndexStatus status)
  {
    ArgumentNullException.ThrowIfNull(status);
    if (status.NeedsRebuild)
    {
      return (IndexStatusKind.Failed, NeedsRebuild);
    }

    if (status.PendingChanges > 0)
    {
      return (IndexStatusKind.Indexing, string.Create(CultureInfo.InvariantCulture, $"Indexing {status.PendingChanges:N0} {Changes(status.PendingChanges)}"));
    }

    if (status.FailedChanges > 0)
    {
      return (IndexStatusKind.Failed, string.Create(CultureInfo.InvariantCulture, $"{status.FailedChanges:N0} {Changes(status.FailedChanges)} could not be indexed"));
    }

    return (IndexStatusKind.UpToDate, UpToDate);
  }

  private static string Changes(int count) => count == 1 ? "change" : "changes";
}