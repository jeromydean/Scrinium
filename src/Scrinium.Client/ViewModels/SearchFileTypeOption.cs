using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>One file type check box of the filter panel.</summary>
public sealed partial class SearchFileTypeOption : ObservableObject
{
  /// <summary>Creates the check box for <paramref name="fileType"/>, not ticked.</summary>
  public SearchFileTypeOption(SearchFileType fileType)
  {
    ArgumentNullException.ThrowIfNull(fileType);
    FileType = fileType;
  }

  /// <summary>The file type.</summary>
  public SearchFileType FileType { get; }

  /// <summary>The name shown next to the check box.</summary>
  public string Label => FileType.Label;

  /// <summary>How many documents the option would match (POC-6), or <c>null</c> while unknown.</summary>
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
  public string AccessibleLabel => FacetCountText.AccessibleLabel(Label, Count);

  /// <summary><c>true</c> when the box is ticked.</summary>
  [ObservableProperty]
  public partial bool IsSelected { get; set; }
}