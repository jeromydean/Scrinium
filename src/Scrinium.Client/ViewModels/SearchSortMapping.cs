using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>Maps the sort box and the table headers (a field and a direction, UI-30) to the API's order, and describes it.</summary>
public static class SearchSortMapping
{
  /// <summary>Returns the order the API sorts by; <see cref="SearchSortField.Relevance"/> ignores <paramref name="descending"/>.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="field"/> isn't a known field.</exception>
  public static SearchSort ToSort(SearchSortField field, bool descending) => field switch
  {
    SearchSortField.Relevance => SearchSort.Relevance,
    SearchSortField.Uploaded => descending ? SearchSort.UploadedNewest : SearchSort.UploadedOldest,
    SearchSortField.DocumentNumber => descending ? SearchSort.DocumentNumberDescending : SearchSort.DocumentNumberAscending,
    SearchSortField.Title => descending ? SearchSort.TitleDescending : SearchSort.TitleAscending,
    SearchSortField.Author => descending ? SearchSort.AuthorDescending : SearchSort.AuthorAscending,
    SearchSortField.Pages => descending ? SearchSort.PagesDescending : SearchSort.PagesAscending,
    SearchSortField.FileType => descending ? SearchSort.FileTypeDescending : SearchSort.FileTypeAscending,
    SearchSortField.Due => descending ? SearchSort.DueDescending : SearchSort.DueAscending,
    SearchSortField.DocumentDate => descending ? SearchSort.DocumentDateDescending : SearchSort.DocumentDateAscending,
    _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unknown sort field."),
  };

  /// <summary>
  /// Returns the direction as words: "A to Z" or "Z to A" for text, "newest first" or "oldest first" for the upload
  /// time, "low first" or "high first" for the number, "most first" or "fewest first" for pages; empty for relevance.
  /// </summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="field"/> isn't a known field.</exception>
  public static string DirectionText(SearchSortField field, bool descending) => field switch
  {
    SearchSortField.Relevance => string.Empty,
    SearchSortField.Due => descending ? "latest first" : "earliest first",
    SearchSortField.DocumentDate or SearchSortField.Uploaded => descending ? "newest first" : "oldest first",
    SearchSortField.DocumentNumber => descending ? "high first" : "low first",
    SearchSortField.Pages => descending ? "most first" : "fewest first",
    SearchSortField.Title or SearchSortField.Author or SearchSortField.FileType => descending ? "Z to A" : "A to Z",
    _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unknown sort field."),
  };

  /// <summary>Returns the order for screen readers and tooltips: "Sorted by relevance" or "Sorted by Title, A to Z".</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="field"/> isn't a known field.</exception>
  public static string Describe(SearchSortField field, bool descending) =>
    field == SearchSortField.Relevance
      ? "Sorted by relevance"
      : "Sorted by " + SearchSortFieldOption.For(field).Label + ", " + DirectionText(field, descending);
}