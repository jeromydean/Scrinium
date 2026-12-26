using CommunityToolkit.Mvvm.ComponentModel;

namespace Scrinium.Client.ViewModels;

/// <summary>One button of the quick filter row (UI-46): its text with what is selected, and whether its list is open.</summary>
public sealed partial class QuickFilterViewModel : ObservableObject
{
  /// <summary>Creates the button with nothing selected.</summary>
  /// <exception cref="ArgumentException"><paramref name="name"/> is blank.</exception>
  /// <param name="kind">The filter it changes, or the first of them.</param>
  /// <param name="name">The filter's name.</param>
  /// <param name="alsoKinds">The other filters it changes (WORK-1: the Date button has four).</param>
  public QuickFilterViewModel(SearchFilterKind kind, string name, params IReadOnlyList<SearchFilterKind> alsoKinds)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    ArgumentNullException.ThrowIfNull(alsoKinds);
    Kind = kind;
    Kinds = [kind, .. alsoKinds];
    Name = name;
  }

  /// <summary>The filter it changes.</summary>
  public SearchFilterKind Kind { get; }

  /// <summary>Every filter it changes and its × empties.</summary>
  public IReadOnlyList<SearchFilterKind> Kinds { get; }

  /// <summary>The filter's name, e.g. "Type".</summary>
  public string Name { get; }

  /// <summary>Whether its list is open; never docked.</summary>
  public SidePanelState Panel { get; } = new() { CanDock = false };

  /// <summary>What is selected, e.g. "Invoice" or "2"; <c>null</c> for nothing.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasSelection), nameof(Text), nameof(AccessibleName))]
  public partial string? Selection { get; set; }

  /// <summary>The name before the selection when it isn't <see cref="Name"/>, e.g. "Due" on the Date button (WORK-1); else <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(Text), nameof(AccessibleName))]
  public partial string? SelectionName { get; set; }

  /// <summary><c>false</c> while no document uses the filter and it isn't set (WORK-1): the row leaves it out.</summary>
  [ObservableProperty]
  public partial bool IsAvailable { get; set; } = true;

  /// <summary><c>false</c> while the row is too narrow for the button; its filter is then under More only.</summary>
  [ObservableProperty]
  public partial bool IsShown { get; set; } = true;

  /// <summary><c>true</c> when something is selected: the button is tinted and has an ×.</summary>
  public bool HasSelection => Selection is not null;

  /// <summary>The button's text, e.g. "Type" or "Type: Invoice".</summary>
  public string Text => Selection is null ? Name : (SelectionName ?? Name) + ": " + Selection;

  /// <summary>The button's accessible name, e.g. "Type filter" or "Type filter, Invoice".</summary>
  public string AccessibleName => Selection is null ? Name + " filter" : Name + " filter, " + (SelectionName is null ? Selection : SelectionName + ": " + Selection);

  /// <summary>The ×'s tooltip and accessible name.</summary>
  public string ClearName => "Clear the " + Name + " filter";
}