namespace Scrinium.Client.ViewModels;

/// <summary>How picked and left-out values read (SEARCH-23): in the chips, on the quick filter buttons and in the lists.</summary>
public static class FilterWords
{
  /// <summary>The help text of every option, naming the key.</summary>
  public const string MinusKeyHelp = "Press minus to leave it out";

  /// <summary>The help text of a left-out option.</summary>
  public const string MinusKeyUndoHelp = "Press minus to stop leaving it out";

  /// <summary>The words of a filter's values: the picked names, then "not Receipt" for each left-out one, then <paramref name="hasAny"/>.</summary>
  /// <param name="picked">The picked names.</param>
  /// <param name="leftOut">The left-out names, without a "none" row.</param>
  /// <param name="hasAny">What leaving out the "none" row means, e.g. "has a type"; <c>null</c> when it isn't left out.</param>
  /// <exception cref="ArgumentNullException"><paramref name="picked"/> or <paramref name="leftOut"/> is null.</exception>
  public static IReadOnlyList<string> Of(IEnumerable<string> picked, IEnumerable<string> leftOut, string? hasAny = null)
  {
    ArgumentNullException.ThrowIfNull(picked);
    ArgumentNullException.ThrowIfNull(leftOut);
    return [.. picked, .. leftOut.Select(name => "not " + name), .. hasAny is null ? Array.Empty<string>() : [hasAny]];
  }

  /// <summary>The words of a list of options.</summary>
  /// <param name="options">The options, in order.</param>
  /// <param name="name">An option's name.</param>
  /// <exception cref="ArgumentNullException"><paramref name="options"/> or <paramref name="name"/> is null.</exception>
  public static IReadOnlyList<string> Of<T>(IEnumerable<T> options, Func<T, string> name)
    where T : SelectableFilterOption
  {
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(name);
    List<T> all = options.ToList();
    return Of(all.Where(o => o.IsSelected).Select(name), all.Where(o => o.IsExcluded).Select(name));
  }

  internal static string ExcludeText(bool isExcluded) => isExcluded ? "Put back" : "Leave out";

  internal static string ExcludeName(string label, bool isExcluded) => isExcluded ? "Stop leaving out " + label : "Leave out " + label;

  // Ends with a comma, as FacetCountText.AccessibleLabel does, so the filter's name can follow.
  internal static string LeftOutLabel(string label) => label + ", left out,";
}