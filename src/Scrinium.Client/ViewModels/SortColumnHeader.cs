using CommunityToolkit.Mvvm.ComponentModel;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One sortable header of the results table (UI-30): its label, whether the results are sorted by it, and its
/// arrow and accessible name. A click runs <see cref="SearchViewModel.SortByColumnCommand"/> with <see cref="Field"/>.
/// </summary>
public sealed partial class SortColumnHeader : ObservableObject
{
  /// <summary>Creates the header of <paramref name="field"/>, not active.</summary>
  /// <param name="field">What the column sorts by.</param>
  /// <param name="label">The header text, e.g. "No.".</param>
  /// <param name="spokenName">The column's name for screen readers, e.g. "number".</param>
  /// <exception cref="ArgumentException"><paramref name="label"/> or <paramref name="spokenName"/> is blank.</exception>
  public SortColumnHeader(SearchSortField field, string label, string spokenName)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(label);
    ArgumentException.ThrowIfNullOrWhiteSpace(spokenName);
    Field = field;
    Label = label;
    SpokenName = spokenName;
  }

  /// <summary>What the column sorts by.</summary>
  public SearchSortField Field { get; }

  /// <summary>The header text.</summary>
  public string Label { get; }

  /// <summary>The column's name in <see cref="AccessibleName"/>.</summary>
  public string SpokenName { get; }

  /// <summary><c>true</c> when the results are sorted by this column.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ShowsAscending), nameof(ShowsDescending), nameof(AccessibleName))]
  public partial bool IsActive { get; private set; }

  /// <summary><c>true</c> when the column is active and sorted descending.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ShowsAscending), nameof(ShowsDescending), nameof(AccessibleName))]
  public partial bool IsDescending { get; private set; }

  /// <summary><c>true</c> when the header shows an up arrow.</summary>
  public bool ShowsAscending => IsActive && !IsDescending;

  /// <summary><c>true</c> when the header shows a down arrow.</summary>
  public bool ShowsDescending => IsActive && IsDescending;

  /// <summary>"Sort by Title", plus ", sorted A to Z" when the column is active.</summary>
  public string AccessibleName =>
    IsActive ? "Sort by " + SpokenName + ", sorted " + SearchSortMapping.DirectionText(Field, IsDescending) : "Sort by " + SpokenName;

  /// <summary>Shows the current order: active when it is by <see cref="Field"/>.</summary>
  public void Update(SearchSortField field, bool descending)
  {
    IsActive = field == Field;
    IsDescending = IsActive && descending;
  }
}