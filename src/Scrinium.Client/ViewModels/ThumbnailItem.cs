using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Scrinium.Client.ViewModels;

/// <summary>One entry of the viewer's thumbnail strip: a sheet of the open bundle.</summary>
public sealed partial class ThumbnailItem : ObservableObject
{
  /// <summary>Creates the entry for the sheet at <paramref name="index"/> in its bundle.</summary>
  /// <param name="sheetId">The sheet.</param>
  /// <param name="index">The sheet's 0-based position in the bundle.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is negative.</exception>
  public ThumbnailItem(Guid sheetId, int index)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(index);
    SheetId = sheetId;
    Index = index;
  }

  /// <summary>The sheet.</summary>
  public Guid SheetId { get; }

  /// <summary>The sheet's 0-based position in the bundle.</summary>
  public int Index { get; }

  /// <summary>The sheet's 1-based page number.</summary>
  public int PageNumber => Index + 1;

  /// <summary>"Page {n}", shown under the image.</summary>
  public string Label => string.Format(CultureInfo.InvariantCulture, "Page {0}", PageNumber);

  /// <summary>The thumbnail's image bytes; <c>null</c> until loaded or when loading failed.</summary>
  [ObservableProperty]
  public partial byte[]? Image { get; internal set; }

  /// <summary><c>true</c> for the page the viewer shows.</summary>
  [ObservableProperty]
  public partial bool IsCurrent { get; internal set; }

  /// <summary><c>true</c> when the thumbnail could not be loaded.</summary>
  [ObservableProperty]
  public partial bool HasFailed { get; internal set; }
}