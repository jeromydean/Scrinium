using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;
using Scrinium.Client.Home;
using Scrinium.Client.Processing;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One of the user's newest uploads on Home (UI-23a). A refresh gives the same row its new state, so a row keeps the
/// keyboard focus while its upload goes on.
/// </summary>
public sealed partial class HomeUploadRow : ObservableObject
{
  /// <summary>Creates the row.</summary>
  /// <param name="entry">The upload.</param>
  public HomeUploadRow(UploadEntry entry)
  {
    ArgumentNullException.ThrowIfNull(entry);
    Entry = entry;
  }

  /// <summary>The upload.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(FileName), nameof(StageText), nameof(Fraction), nameof(IsProcessing), nameof(IsFailed), nameof(IsReady), nameof(Reason), nameof(AccessibleName))]
  public partial UploadEntry Entry { get; internal set; }

  /// <summary>The file's name.</summary>
  public string FileName => Entry.DisplayFileName;

  /// <summary>What it is doing: "OCR 14 / 38" or "Converting to PDF".</summary>
  public string StageText => HomeText.Stage(Entry);

  /// <summary>How far it is, 0 to 1.</summary>
  public double Fraction => HomeText.Fraction(Entry);

  /// <summary><c>true</c> while it is processed.</summary>
  public bool IsProcessing => Entry.State == UploadEntry.ProcessingState;

  /// <summary><c>true</c> when it failed.</summary>
  public bool IsFailed => Entry.State == UploadEntry.FailedState;

  /// <summary><c>true</c> when it is done.</summary>
  public bool IsReady => Entry.State == UploadEntry.ReadyState;

  /// <summary>Why it failed, otherwise <c>null</c>.</summary>
  public string? Reason => IsFailed ? UploadText.Status(Entry) : null;

  /// <summary>The row's accessible name and tooltip.</summary>
  public string AccessibleName => FileName + ": " + StageText;
}