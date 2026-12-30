using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One entry of a document's page strip (a sheet of the open bundle), or of the preview's Hits tab
/// (a matching page, UI-18). Its thumbnail arrives while it is on screen.
/// </summary>
public sealed partial class ThumbnailItem : ObservableObject, IThumbnailTarget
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

  /// <summary>"Sheet {n}", shown under the image.</summary>
  public string Label => string.Format(CultureInfo.InvariantCulture, "Sheet {0}", PageNumber);

  /// <summary>The thumbnail's image bytes; <c>null</c> until loaded or when loading failed.</summary>
  [ObservableProperty]
  public partial byte[]? Image { get; internal set; }

  /// <summary><c>true</c> for the page the viewer shows.</summary>
  [ObservableProperty]
  public partial bool IsCurrent { get; internal set; }

  /// <summary><c>true</c> when the thumbnail could not be loaded.</summary>
  [ObservableProperty]
  public partial bool HasFailed { get; internal set; }

  /// <summary>
  /// The page's place among find's matching pages (1 for the first), or <c>null</c> when it doesn't
  /// match or nothing is found (UI-18). It is not a count of hits on the page.
  /// </summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasFindMark), nameof(FindMarkText))]
  public partial int? FindOrder { get; internal set; }

  /// <summary><c>true</c> when the page matches find (the strip shows its accent dot).</summary>
  public bool HasFindMark => FindOrder is not null;

  /// <summary>The accent dot's number, or empty.</summary>
  public string FindMarkText => FindOrder is int order ? order.ToString(CultureInfo.InvariantCulture) : string.Empty;

  void IThumbnailTarget.SetImage(byte[]? image) => Image = image;

  void IThumbnailTarget.MarkFailed() => HasFailed = true;
}