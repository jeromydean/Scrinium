using System.Globalization;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// How long the first page of a search took (UI-47), in milliseconds. The first four contain each other, so they don't add up.
/// </summary>
/// <param name="TotalMs">In the app: from sending the request to having read the answer.</param>
/// <param name="ServerMs">In the API: handling the search, database reads included; <c>null</c> when it didn't say.</param>
/// <param name="IndexRoundTripMs">In the API: asking the search index, with the network between them; <c>null</c> when it wasn't asked.</param>
/// <param name="IndexMs">The search index's own time.</param>
/// <param name="FilterCountsMs">In the app: the separate request for the filter counts; <c>null</c> until it has answered, or without one.</param>
public sealed record SearchTimings(long TotalMs, long? ServerMs, long? IndexRoundTripMs, long IndexMs, long? FilterCountsMs = null)
{
  /// <summary>Returns the timings line by line, a part indented below what contains it.</summary>
  public string Describe()
  {
    List<string> lines = [Line(0, "Total", TotalMs)];
    if (ServerMs is { } server)
    {
      lines.Add(Line(1, "Server", server));
    }

    if (IndexRoundTripMs is { } roundTrip)
    {
      lines.Add(Line(2, "Search index, with its network", roundTrip));
      lines.Add(Line(3, "Search index", IndexMs));
    }

    if (FilterCountsMs is { } counts)
    {
      lines.Add(Line(0, "Filter counts", counts));
    }

    return string.Join('\n', lines);
  }

  private static string Line(int depth, string label, long milliseconds) =>
    new string(' ', depth * 3) + string.Format(CultureInfo.InvariantCulture, "{0}: {1:N0} ms", label, milliseconds);
}