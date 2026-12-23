using Scrinium.Client.Api.Health;

namespace Scrinium.Client.Health;

/// <summary>One past rebuild on the Search index page (ADMIN-1): who, when, how long and the result.</summary>
/// <param name="Rebuild">The rebuild.</param>
/// <param name="WhenText">"since 21 Dec 14:02"-style start, e.g. "23 Dec 14:02".</param>
/// <param name="TookText">How long it ran, e.g. "3 min", or <c>null</c> when it never started.</param>
public sealed record RebuildRowItem(SearchIndexRebuild Rebuild, string WhenText, string? TookText)
{
  /// <summary>Who started it, or "Someone" when unknown.</summary>
  public string Who => string.IsNullOrWhiteSpace(Rebuild.RequestedByName) ? "Someone" : Rebuild.RequestedByName;

  /// <summary>"Done", "Failed: …", "Cancelled", or the state while it runs.</summary>
  public string ResultText => Rebuild.State switch
  {
    "done" => "Done",
    "failed" => Rebuild.LastError is null ? "Failed" : "Failed: " + Rebuild.LastError,
    "cancelled" => "Cancelled",
    _ => SearchIndexText.State(Rebuild.State),
  };

  /// <summary><c>true</c> when it failed.</summary>
  public bool IsFailed => Rebuild.State == "failed";
}