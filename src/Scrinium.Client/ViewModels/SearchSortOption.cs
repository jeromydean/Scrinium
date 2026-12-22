using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>One entry of the sort box.</summary>
/// <param name="Sort">The order.</param>
/// <param name="Label">The text shown, e.g. "Newest uploaded".</param>
public sealed record SearchSortOption(SearchSort Sort, string Label)
{
  /// <summary>Every entry, in the order the box shows them; the first is the default.</summary>
  public static IReadOnlyList<SearchSortOption> All { get; } =
  [
    new(SearchSort.Relevance, "Relevance"),
    new(SearchSort.UploadedNewest, "Newest uploaded"),
    new(SearchSort.UploadedOldest, "Oldest uploaded"),
    new(SearchSort.DocumentNumber, "Document number"),
  ];

  /// <summary>Returns <see cref="Label"/>, so the box shows the text.</summary>
  public override string ToString() => Label;
}