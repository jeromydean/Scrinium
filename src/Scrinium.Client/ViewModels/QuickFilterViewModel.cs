using CommunityToolkit.Mvvm.ComponentModel;

namespace Scrinium.Client.ViewModels;

/// <summary>One button of the quick filter row (UI-46): its text with what is selected, and whether its list is open.</summary>
public sealed partial class QuickFilterViewModel : ObservableObject
{
  /// <summary>Creates the button with nothing selected.</summary>
  /// <exception cref="ArgumentException"><paramref name="name"/> is blank.</exception>
  public QuickFilterViewModel(SearchFilterKind kind, string name)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    Kind = kind;
    Name = name;
  }

  /// <summary>The filter it changes.</summary>
  public SearchFilterKind Kind { get; }

  /// <summary>The filter's name, e.g. "Type".</summary>
  public string Name { get; }

  /// <summary>Whether its list is open; never docked.</summary>
  public SidePanelState Panel { get; } = new() { CanDock = false };

  /// <summary>What is selected, e.g. "Invoice" or "2"; <c>null</c> for nothing.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasSelection), nameof(Text), nameof(AccessibleName))]
  public partial string? Selection { get; set; }

  /// <summary><c>false</c> while the row is too narrow for the button; its filter is then under More only.</summary>
  [ObservableProperty]
  public partial bool IsShown { get; set; } = true;

  /// <summary><c>true</c> when something is selected: the button is tinted and has an ×.</summary>
  public bool HasSelection => Selection is not null;

  /// <summary>The button's text, e.g. "Type" or "Type: Invoice".</summary>
  public string Text => Selection is null ? Name : Name + ": " + Selection;

  /// <summary>The button's accessible name, e.g. "Type filter" or "Type filter, Invoice".</summary>
  public string AccessibleName => Selection is null ? Name + " filter" : Name + " filter, " + Selection;

  /// <summary>The ×'s tooltip and accessible name.</summary>
  public string ClearName => "Clear the " + Name + " filter";
}