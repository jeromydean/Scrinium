namespace Scrinium.Client.ViewModels;

/// <summary>One entry of the sort box (UI-30).</summary>
/// <param name="Field">What it sorts by.</param>
/// <param name="Label">The text shown, e.g. "Title".</param>
/// <param name="DefaultDescending">The direction a first choice of the field gets: newest uploaded, newest document date and most pages first, everything else ascending.</param>
public sealed record SearchSortFieldOption(SearchSortField Field, string Label, bool DefaultDescending)
{
  /// <summary>Every entry, in the order the box shows them; the first is the default.</summary>
  public static IReadOnlyList<SearchSortFieldOption> All { get; } =
  [
    new(SearchSortField.Relevance, "Relevance", false),
    new(SearchSortField.Uploaded, "Uploaded", true),
    new(SearchSortField.DocumentNumber, "Document number", false),
    new(SearchSortField.Title, "Title", false),
    new(SearchSortField.Author, "Author", false),
    new(SearchSortField.Pages, "Sheets", true),
    new(SearchSortField.FileType, "File type", false),
    new(SearchSortField.Due, "Due date", false),
    new(SearchSortField.DocumentDate, "Document date", true),
  ];

  /// <summary>Returns the entry of <paramref name="field"/>.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="field"/> isn't a known field.</exception>
  public static SearchSortFieldOption For(SearchSortField field) =>
    All.FirstOrDefault(o => o.Field == field) ?? throw new ArgumentOutOfRangeException(nameof(field), field, "Unknown sort field.");

  /// <summary>Returns <see cref="Label"/>, so the box shows the text.</summary>
  public override string ToString() => Label;
}