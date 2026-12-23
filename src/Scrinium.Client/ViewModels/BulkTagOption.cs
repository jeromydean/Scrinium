using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One tag in bulk Tag's list (POC-5): ticked when every selected document has it, partly ticked when some do, not
/// ticked when none do. Clicking cycles through ticked (add to all), not ticked (remove from all) and, when it started
/// partly ticked, back to leaving it as it is.
/// </summary>
public sealed partial class BulkTagOption : ObservableObject
{
  /// <summary>Creates the option.</summary>
  /// <param name="tag">The tag.</param>
  /// <param name="onCount">How many selected documents have it.</param>
  /// <param name="total">How many documents are selected.</param>
  /// <exception cref="ArgumentNullException"><paramref name="tag"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException">A count is negative, or <paramref name="onCount"/> is above <paramref name="total"/>.</exception>
  public BulkTagOption(TagSummary tag, int onCount, int total)
  {
    ArgumentNullException.ThrowIfNull(tag);
    ArgumentOutOfRangeException.ThrowIfNegative(onCount);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(onCount, total);
    Tag = tag;
    OnCount = onCount;
    Total = total;
    Initial = onCount == 0 ? false : onCount == total ? true : null;
    IsChecked = Initial;
  }

  /// <summary>The tag.</summary>
  public TagSummary Tag { get; }

  /// <summary>Its colours.</summary>
  public TagSwatch Swatch => TagPalette.Find(Tag.Color);

  /// <summary>How many selected documents have it.</summary>
  public int OnCount { get; }

  /// <summary>How many documents are selected.</summary>
  public int Total { get; }

  /// <summary>The state it started in: <c>true</c> all, <c>false</c> none, <c>null</c> some.</summary>
  public bool? Initial { get; }

  /// <summary>Ticked (add to all), not ticked (remove from all) or partly ticked (leave as it is).</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(Adds), nameof(Removes), nameof(StateText), nameof(AccessibleName))]
  public partial bool? IsChecked { get; set; }

  /// <summary><c>true</c> when applying adds the tag to some documents.</summary>
  public bool Adds => IsChecked == true && OnCount < Total;

  /// <summary><c>true</c> when applying removes the tag from some documents.</summary>
  public bool Removes => IsChecked == false && OnCount > 0;

  /// <summary>"on 3 of 5" for a partly applied tag, "add", "remove", or empty.</summary>
  public string StateText =>
    Adds ? "add" : Removes ? "remove" : IsChecked is null ? string.Format(CultureInfo.InvariantCulture, "on {0} of {1}", OnCount, Total) : string.Empty;

  /// <summary>The screen reader label, e.g. "Finance, on 3 of 5".</summary>
  public string AccessibleName => StateText.Length == 0 ? Tag.Name : string.Concat(Tag.Name, ", ", StateText);

  /// <summary>Marks the tag to be added to every selected document.</summary>
  public void MarkAdd() => IsChecked = true;

  /// <summary>Cycles: ticked, not ticked, then back to partly ticked when it started that way.</summary>
  [RelayCommand]
  private void Toggle() => IsChecked = IsChecked switch
  {
    true => false,
    false => Initial is null ? null : true,
    null => true,
  };
}