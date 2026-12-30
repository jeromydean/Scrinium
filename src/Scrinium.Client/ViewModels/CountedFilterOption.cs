using CommunityToolkit.Mvvm.ComponentModel;

namespace Scrinium.Client.ViewModels;

/// <summary>A filter option with the number of documents it would match (POC-6).</summary>
public abstract partial class CountedFilterOption : ObservableObject
{
  /// <summary>The text shown.</summary>
  public abstract string Label { get; }

  /// <summary>How many documents the option would match, or <c>null</c> while unknown.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(CountText), nameof(HasCount), nameof(IsZeroCount), nameof(AccessibleLabel))]
  public partial long? Count { get; set; }

  /// <summary>The count beside the option ("1,284"), or empty while unknown.</summary>
  public string CountText => FacetCountText.Of(Count);

  /// <summary><c>true</c> when a count is known.</summary>
  public bool HasCount => Count is not null;

  /// <summary><c>true</c> when the count is 0 (shown fainter; the option stays clickable).</summary>
  public bool IsZeroCount => Count == 0;

  /// <summary>The label for the accessible name, with the count when known (<see cref="FacetCountText.AccessibleLabel"/>).</summary>
  public virtual string AccessibleLabel => FacetCountText.AccessibleLabel(Label, Count);
}