using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The filter by one of a document's own days (WORK-1): the document date, the due date or the expiry date. Either one named
/// choice or a range is set; choosing one clears the other.
/// </summary>
public sealed partial class DayFilterViewModel : ObservableObject
{
  // True while one side clears the other, so only one change is raised.
  private bool _changing;

  private DayFilterViewModel(SearchFilterKind kind, string name, string noun, IReadOnlyList<DayChoiceOption> choices)
  {
    Kind = kind;
    Name = name;
    RangeError = "The " + noun + " 'from' date is after the 'to' date.";
    Choices = choices;
    foreach (DayChoiceOption choice in choices)
    {
      choice.PropertyChanged += OnChoiceChanged;
    }
  }

  /// <summary>Raised once per change of what the filter asks for.</summary>
  public event EventHandler? Changed;

  /// <summary>Which filter it is.</summary>
  public SearchFilterKind Kind { get; }

  /// <summary>The filter's name, e.g. "Due".</summary>
  public string Name { get; }

  /// <summary>The message for a first day after the last.</summary>
  public string RangeError { get; }

  /// <summary>The named choices, "No … date" last.</summary>
  public IReadOnlyList<DayChoiceOption> Choices { get; }

  /// <summary>Whether the range's date pickers are shown.</summary>
  [ObservableProperty]
  public partial bool IsRangeOpen { get; set; }

  /// <summary>The range's first day, or <c>null</c>. Only the date part counts.</summary>
  [ObservableProperty]
  public partial DateTime? From { get; set; }

  /// <summary>The range's last day, or <c>null</c>. Only the date part counts.</summary>
  [ObservableProperty]
  public partial DateTime? To { get; set; }

  /// <summary>The accessible name of the Range… button.</summary>
  public string RangeName => Name + " range";

  /// <summary>The accessible name of the range's first picker.</summary>
  public string FromName => Name + " from filter";

  /// <summary>The accessible name of the range's second picker.</summary>
  public string ToName => Name + " to filter";

  /// <summary>What to ask the API for.</summary>
  public DaySelection Selection => new(SelectedChoice?.Choice, ToDay(From), ToDay(To));

  /// <summary><c>true</c> when the filter is set.</summary>
  public bool IsSet => !Selection.IsEmpty;

  /// <summary>Whether the range runs backwards, so it can't be sent.</summary>
  public bool IsRangeInvalid => Selection is { From: { } from, To: { } to } && from > to;

  /// <summary>The filter in words: the choice's label, "none" for documents without the date, or the range; <c>null</c> when not set.</summary>
  public string? Description => SelectedChoice is { } choice
    ? choice.Choice == DayChoiceNames.None ? "none" : choice.Label
    : SearchFilterChips.DescribeRange(From, To);

  private DayChoiceOption? SelectedChoice => Choices.FirstOrDefault(c => c.IsSelected);

  /// <summary>Creates the due date's filter.</summary>
  public static DayFilterViewModel ForDue() => new(SearchFilterKind.Due, "Due", "due",
  [
    new(DayChoiceNames.Overdue, "Overdue"),
    new(DayChoiceNames.Today, "Today"),
    new(DayChoiceNames.Next7, "Next 7 days"),
    new(DayChoiceNames.Next30, "Next 30 days"),
    new(DayChoiceNames.None, "No due date"),
  ]);

  /// <summary>Creates the expiry date's filter.</summary>
  public static DayFilterViewModel ForExpires() => new(SearchFilterKind.Expires, "Expires", "expiry",
  [
    new(DayChoiceNames.Expired, "Expired"),
    new(DayChoiceNames.Next30, "Next 30 days"),
    new(DayChoiceNames.Next90, "Next 90 days"),
    new(DayChoiceNames.None, "No expiry date"),
  ]);

  /// <summary>Creates the document date's filter.</summary>
  public static DayFilterViewModel ForDocumentDate() => new(SearchFilterKind.DocumentDate, "Document date", "document date's",
  [
    new(DayChoiceNames.ThisMonth, "This month"),
    new(DayChoiceNames.LastMonth, "Last month"),
    new(DayChoiceNames.ThisYear, "This year"),
    new(DayChoiceNames.LastYear, "Last year"),
    new(DayChoiceNames.None, "No document date"),
  ]);

  /// <summary>Empties the filter; raises <see cref="Changed"/> when it was set.</summary>
  public void Clear()
  {
    if (!IsSet)
    {
      return;
    }

    ChangeOnce(() =>
    {
      ClearChoices(except: null);
      From = null;
      To = null;
    });
  }

  /// <summary>Shows the counts (0 for a choice the answer lacks), or none without an answer.</summary>
  /// <param name="counts">The answer's choices, or <c>null</c>.</param>
  public void ApplyCounts(IReadOnlyList<FacetDayChoice>? counts)
  {
    foreach (DayChoiceOption choice in Choices)
    {
      choice.Count = counts is null ? null : counts.FirstOrDefault(c => c.Choice == choice.Choice)?.Count ?? 0;
    }
  }

  private void OnChoiceChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName != nameof(DayChoiceOption.IsSelected) || _changing || sender is not DayChoiceOption choice)
    {
      return;
    }

    ChangeOnce(() =>
    {
      if (choice.IsSelected)
      {
        ClearChoices(choice);
        From = null;
        To = null;
      }
    });
  }

  partial void OnFromChanged(DateTime? value) => OnRangeChanged(value);

  partial void OnToChanged(DateTime? value) => OnRangeChanged(value);

  // A day entered by hand replaces the choice.
  private void OnRangeChanged(DateTime? value)
  {
    if (!_changing)
    {
      ChangeOnce(() =>
      {
        if (value is not null)
        {
          ClearChoices(except: null);
        }
      });
    }
  }

  private void ChangeOnce(Action change)
  {
    _changing = true;
    try
    {
      change();
    }
    finally
    {
      _changing = false;
    }

    Changed?.Invoke(this, EventArgs.Empty);
  }

  private void ClearChoices(DayChoiceOption? except)
  {
    foreach (DayChoiceOption choice in Choices.Where(c => c != except))
    {
      choice.IsSelected = false;
    }
  }

  private static DateOnly? ToDay(DateTime? value) => value is DateTime day ? DateOnly.FromDateTime(day) : null;
}