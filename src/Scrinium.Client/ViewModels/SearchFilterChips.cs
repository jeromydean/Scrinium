using System.Globalization;

namespace Scrinium.Client.ViewModels;

/// <summary>Builds the filter chips for the filters set in the panel, in the panel's order.</summary>
public static class SearchFilterChips
{
  private const string DayFormat = "d MMM yyyy";

  private static readonly char[] NumberSeparators = [',', ' ', '\t', '\r', '\n'];

  /// <summary>
  /// Returns one chip per set filter: "File: PDF, DOCX", "Uploaded: last 30 days",
  /// "Uploaded: 1 Dec 2026 – 18 Dec 2026", "Created: from 1 Jan 2020", "Created: until 1 Jan 2020",
  /// "Document: 10423, 10424", "Author: Morgan", "File name: lease", "Uploaded by: Me, Jordan Lee".
  /// </summary>
  /// <param name="filters">The filter panel.</param>
  /// <exception cref="ArgumentNullException"><paramref name="filters"/> is null.</exception>
  public static IReadOnlyList<SearchFilterChip> For(SearchFiltersViewModel filters)
  {
    ArgumentNullException.ThrowIfNull(filters);

    List<SearchFilterChip> chips = [];
    List<string> types = filters.FileTypes.Where(t => t.IsSelected).Select(t => t.Label).ToList();
    if (types.Count > 0)
    {
      chips.Add(new SearchFilterChip(SearchFilterKind.FileType, "File: " + string.Join(", ", types)));
    }

    string? uploaded = filters.UploadedPreset == UploadedPreset.None
      ? DescribeRange(filters.UploadedFrom, filters.UploadedTo)
      : DescribePreset(filters.UploadedPreset);
    if (uploaded is not null)
    {
      chips.Add(new SearchFilterChip(SearchFilterKind.Uploaded, "Uploaded: " + uploaded));
    }

    if (DescribeRange(filters.CreatedFrom, filters.CreatedTo) is string created)
    {
      chips.Add(new SearchFilterChip(SearchFilterKind.Created, "Created: " + created));
    }

    if (!string.IsNullOrWhiteSpace(filters.DocumentNumbers))
    {
      string numbers = string.Join(", ", filters.DocumentNumbers.Split(NumberSeparators, StringSplitOptions.RemoveEmptyEntries));
      chips.Add(new SearchFilterChip(SearchFilterKind.DocumentNumber, "Document: " + numbers));
    }

    if (!string.IsNullOrWhiteSpace(filters.Author))
    {
      chips.Add(new SearchFilterChip(SearchFilterKind.Author, "Author: " + filters.Author.Trim()));
    }

    if (!string.IsNullOrWhiteSpace(filters.FileName))
    {
      chips.Add(new SearchFilterChip(SearchFilterKind.FileName, "File name: " + filters.FileName.Trim()));
    }

    List<string> documentTypes = filters.SelectedDocumentTypes.Select(o => o.Name).ToList();
    if (documentTypes.Count > 0)
    {
      chips.Add(new SearchFilterChip(SearchFilterKind.DocumentType, "Type: " + string.Join(", ", documentTypes)));
    }

    List<string> tags = filters.SelectedTags.Select(o => o.Name).ToList();
    if (tags.Count > 0)
    {
      chips.Add(new SearchFilterChip(SearchFilterKind.Tag, "Tag: " + string.Join(", ", tags)));
    }

    if (filters.RoutedToMe)
    {
      chips.Add(new SearchFilterChip(SearchFilterKind.RoutedToMe, "Routed to me"));
    }

    List<string> uploaders = filters.SelectedUploaders.Select(o => o.Label).ToList();
    if (uploaders.Count > 0)
    {
      chips.Add(new SearchFilterChip(SearchFilterKind.UploadedBy, "Uploaded by: " + string.Join(", ", uploaders)));
    }

    return chips;
  }

  /// <summary>Returns "today", "last 7 days", "last 30 days" or "this year"; <c>null</c> for none.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="preset"/> isn't a known preset.</exception>
  public static string? DescribePreset(UploadedPreset preset) => preset switch
  {
    UploadedPreset.None => null,
    UploadedPreset.Today => "today",
    UploadedPreset.Last7Days => "last 7 days",
    UploadedPreset.Last30Days => "last 30 days",
    UploadedPreset.ThisYear => "this year",
    _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unknown preset."),
  };

  /// <summary>
  /// Returns "1 Dec 2026 – 18 Dec 2026", "from 1 Dec 2026" or "until 18 Dec 2026"; <c>null</c> when
  /// neither day is set.
  /// </summary>
  public static string? DescribeRange(DateTime? from, DateTime? to) => (from, to) switch
  {
    (DateTime f, DateTime t) => Day(f) + " – " + Day(t),
    (DateTime f, null) => "from " + Day(f),
    (null, DateTime t) => "until " + Day(t),
    _ => null,
  };

  private static string Day(DateTime day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);
}