using CommunityToolkit.Mvvm.ComponentModel;

namespace Scrinium.Client.ViewModels;

/// <summary>A barcode in the inspector's Text tab (ING-8): its value, its type and its copy button.</summary>
public sealed partial class PageBarcodeItem : ObservableObject
{
  private readonly TimeProvider _timeProvider;

  // Bumped by every copy; only the last one's timer ends "Copied".
  private int _copies;

  /// <summary>Creates the item.</summary>
  /// <param name="typeText">The type in words, e.g. "QR code".</param>
  /// <param name="value">The text the barcode holds.</param>
  /// <param name="timeProvider">The clock of "Copied".</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public PageBarcodeItem(string typeText, string value, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(typeText);
    ArgumentNullException.ThrowIfNull(value);
    ArgumentNullException.ThrowIfNull(timeProvider);
    TypeText = typeText;
    Value = value;
    _timeProvider = timeProvider;
  }

  /// <summary>The type in words, e.g. "QR code".</summary>
  public string TypeText { get; }

  /// <summary>The text the barcode holds.</summary>
  public string Value { get; }

  /// <summary><c>true</c> for <see cref="InspectorViewModel.CopiedDuration"/> after the value was copied.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(CopyText), nameof(CopyAccessibleName))]
  public partial bool IsCopied { get; private set; }

  /// <summary>The copy button's text.</summary>
  public string CopyText => IsCopied ? "Copied" : "Copy";

  /// <summary>The copy button's name for screen readers; it names the barcode, because a page can have several.</summary>
  public string CopyAccessibleName => IsCopied ? "Barcode copied" : $"Copy {TypeText} {Value}";

  /// <summary>The "Copied" timer; for tests.</summary>
  public Task CopiedExpiry { get; private set; } = Task.CompletedTask;

  /// <summary>The value is on the clipboard: says "Copied" for <see cref="InspectorViewModel.CopiedDuration"/>, from now on when it already says so.</summary>
  public void MarkCopied()
  {
    IsCopied = true;
    CopiedExpiry = EndCopiedLaterAsync(++_copies);
  }

  private async Task EndCopiedLaterAsync(int copy)
  {
    await Task.Delay(InspectorViewModel.CopiedDuration, _timeProvider);
    if (copy == _copies)
    {
      IsCopied = false;
    }
  }
}