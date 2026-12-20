using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The search's filter panel: file name, author, document numbers, file types, and the upload and
/// creation date ranges. The filters apply when the search runs, through <see cref="TryBuild"/>.
/// </summary>
public sealed partial class SearchFiltersViewModel : ObservableObject
{
  /// <summary>The most document numbers one search may filter by (the API's limit per list).</summary>
  public const int MaxDocumentNumbers = 20;

  /// <summary>The error for a document number that isn't a whole number above 0.</summary>
  public const string DocumentNumberError = "Document numbers must be whole numbers above 0, separated by commas.";

  /// <summary>The error for more than <see cref="MaxDocumentNumbers"/> document numbers.</summary>
  public const string TooManyDocumentNumbersError = "Enter at most 20 document numbers.";

  /// <summary>The error for an upload 'from' date after its 'to' date.</summary>
  public const string UploadedRangeError = "The upload 'from' date is after the 'to' date.";

  /// <summary>The error for a creation 'from' date after its 'to' date.</summary>
  public const string CreatedRangeError = "The creation 'from' date is after the 'to' date.";

  private static readonly char[] NumberSeparators = [',', ' ', '\t', '\r', '\n'];

  public SearchFiltersViewModel()
  {
    FileTypes = SearchFileTypes.All.Select(t => new SearchFileTypeOption(t)).ToList();
    foreach (SearchFileTypeOption option in FileTypes)
    {
      option.PropertyChanged += OnFileTypeChanged;
    }
  }

  /// <summary><c>true</c> while the filter panel is shown. Hiding it keeps the filters.</summary>
  [ObservableProperty]
  public partial bool IsOpen { get; set; }

  /// <summary>Words that must all occur in the file name; blank for none.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial string? FileName { get; set; }

  /// <summary>Words that must all occur in the file's author; blank for none.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial string? Author { get; set; }

  /// <summary>Document numbers separated by commas or spaces; blank for none.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial string? DocumentNumbers { get; set; }

  /// <summary>The first upload day, or <c>null</c>. Only the date part counts.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial DateTime? UploadedFrom { get; set; }

  /// <summary>The last upload day, or <c>null</c>. Only the date part counts.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial DateTime? UploadedTo { get; set; }

  /// <summary>The first day the file may have been created on, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial DateTime? CreatedFrom { get; set; }

  /// <summary>The last day the file may have been created on, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial DateTime? CreatedTo { get; set; }

  /// <summary>One check box per file type (<see cref="SearchFileTypes.All"/>).</summary>
  public IReadOnlyList<SearchFileTypeOption> FileTypes { get; }

  /// <summary>
  /// How many filters are set. The file types count as one filter, and so does each date range.
  /// </summary>
  public int ActiveCount =>
    Count(!string.IsNullOrWhiteSpace(FileName))
    + Count(!string.IsNullOrWhiteSpace(Author))
    + Count(!string.IsNullOrWhiteSpace(DocumentNumbers))
    + Count(FileTypes.Any(t => t.IsSelected))
    + Count(UploadedFrom is not null || UploadedTo is not null)
    + Count(CreatedFrom is not null || CreatedTo is not null);

  /// <summary><c>true</c> when at least one filter is set.</summary>
  public bool HasActiveFilters => ActiveCount > 0;

  /// <summary>The filter button's text: "Filters", or "Filters (2)" when two are set.</summary>
  public string Label =>
    ActiveCount == 0 ? "Filters" : string.Format(CultureInfo.InvariantCulture, "Filters ({0})", ActiveCount);

  /// <summary>Empties every filter.</summary>
  public void Clear()
  {
    FileName = null;
    Author = null;
    DocumentNumbers = null;
    UploadedFrom = null;
    UploadedTo = null;
    CreatedFrom = null;
    CreatedTo = null;
    foreach (SearchFileTypeOption option in FileTypes)
    {
      option.IsSelected = false;
    }
  }

  /// <summary>
  /// Builds the <see cref="SearchFilters"/> to send, or explains why the panel's values can't be sent.
  /// </summary>
  /// <param name="filters">The filters; <see cref="SearchFilters.None"/> when none is set or on an error.</param>
  /// <param name="errorMessage">A sentence for the user when invalid, otherwise <c>null</c>.</param>
  /// <returns><c>true</c> when the filters are valid.</returns>
  public bool TryBuild(out SearchFilters filters, out string? errorMessage)
  {
    filters = SearchFilters.None;
    if (!TryParseNumbers(DocumentNumbers, out IReadOnlyList<long> numbers, out errorMessage))
    {
      return false;
    }

    DateOnly? uploadedFrom = ToDay(UploadedFrom);
    DateOnly? uploadedTo = ToDay(UploadedTo);
    if (uploadedFrom > uploadedTo)
    {
      errorMessage = UploadedRangeError;
      return false;
    }

    DateOnly? createdFrom = ToDay(CreatedFrom);
    DateOnly? createdTo = ToDay(CreatedTo);
    if (createdFrom > createdTo)
    {
      errorMessage = CreatedRangeError;
      return false;
    }

    if (ActiveCount == 0)
    {
      return true;
    }

    filters = new SearchFilters
    {
      DocumentNumbers = numbers,
      ContentTypes = FileTypes.Where(t => t.IsSelected).Select(t => t.FileType.ContentType).ToList(),
      FileName = Blank(FileName),
      Author = Blank(Author),
      UploadedFrom = uploadedFrom,
      UploadedTo = uploadedTo,
      CreatedFrom = createdFrom,
      CreatedTo = createdTo,
    };
    return true;
  }

  private static int Count(bool isSet) => isSet ? 1 : 0;

  private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

  private static DateOnly? ToDay(DateTime? value) => value is DateTime day ? DateOnly.FromDateTime(day) : null;

  private static bool TryParseNumbers(string? text, out IReadOnlyList<long> numbers, out string? errorMessage)
  {
    numbers = [];
    errorMessage = null;
    if (string.IsNullOrWhiteSpace(text))
    {
      return true;
    }

    string[] parts = text.Split(NumberSeparators, StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length > MaxDocumentNumbers)
    {
      errorMessage = TooManyDocumentNumbersError;
      return false;
    }

    List<long> parsed = new(parts.Length);
    foreach (string part in parts)
    {
      if (!long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out long number) || number < 1)
      {
        errorMessage = DocumentNumberError;
        return false;
      }

      parsed.Add(number);
    }

    numbers = parsed;
    return true;
  }

  private void OnFileTypeChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(SearchFileTypeOption.IsSelected))
    {
      OnPropertyChanged(nameof(ActiveCount));
      OnPropertyChanged(nameof(Label));
      OnPropertyChanged(nameof(HasActiveFilters));
    }
  }
}