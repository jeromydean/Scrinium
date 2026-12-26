using CommunityToolkit.Mvvm.ComponentModel;

namespace Scrinium.Client.ViewModels;

/// <summary>One named choice of a day filter (WORK-1), e.g. "Overdue", with its count. At most one of a filter is selected.</summary>
public sealed partial class DayChoiceOption : CountedFilterOption
{
  /// <summary>Creates a choice, not selected, without a count.</summary>
  /// <param name="choice">One of <see cref="Api.DayChoiceNames"/>.</param>
  /// <param name="label">The text shown.</param>
  /// <exception cref="ArgumentException">An argument is blank.</exception>
  public DayChoiceOption(string choice, string label)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(choice);
    ArgumentException.ThrowIfNullOrWhiteSpace(label);
    Choice = choice;
    Label = label;
  }

  /// <summary>The choice as the API names it.</summary>
  public string Choice { get; }

  /// <inheritdoc />
  public override string Label { get; }

  /// <summary><c>true</c> when the choice is the filter's.</summary>
  [ObservableProperty]
  public partial bool IsSelected { get; set; }
}