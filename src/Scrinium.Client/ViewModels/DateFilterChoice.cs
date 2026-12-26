using CommunityToolkit.Mvvm.ComponentModel;

namespace Scrinium.Client.ViewModels;

/// <summary>One of the dates the quick filter row's Date list can filter by (WORK-1).</summary>
public sealed partial class DateFilterChoice : ObservableObject
{
  /// <summary>Creates the choice.</summary>
  /// <param name="kind">The date's filter.</param>
  /// <param name="name">The date's name, e.g. "Due".</param>
  /// <exception cref="ArgumentException"><paramref name="name"/> is blank.</exception>
  public DateFilterChoice(SearchFilterKind kind, string name)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    Kind = kind;
    Name = name;
  }

  /// <summary>The date's filter.</summary>
  public SearchFilterKind Kind { get; }

  /// <summary>The date's name.</summary>
  public string Name { get; }

  /// <summary><c>true</c> while the list shows this date's choices.</summary>
  [ObservableProperty]
  public partial bool IsSelected { get; set; }

  /// <summary><c>true</c> while the filter by this date is set (marked with a dot).</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(AccessibleName))]
  public partial bool IsSet { get; set; }

  /// <summary>The accessible name, e.g. "Due" or "Due, set".</summary>
  public string AccessibleName => IsSet ? Name + ", set" : Name;
}