using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;
using Scrinium.Client.Processing;
using Scrinium.Client.Uploads;

namespace Scrinium.Client.ViewModels;

/// <summary>One file in the upload list.</summary>
public sealed partial class UploadItem : ObservableObject
{
  /// <param name="fileName">The file's name.</param>
  public UploadItem(string fileName)
  {
    ArgumentNullException.ThrowIfNull(fileName);
    FileName = fileName;
  }

  /// <summary>The file's name.</summary>
  public string FileName { get; }

  /// <summary>The type and tags the upload is sent with (POC-5).</summary>
  public UploadChoice Choice { get; init; } = UploadChoice.None;

  /// <summary>Their names, shown on the row (POC-5).</summary>
  public UploadGiven Given { get; init; } = UploadGiven.None;

  /// <summary>The upload's ingestion job once the API accepted the file; <c>null</c> before (UI-20).</summary>
  [ObservableProperty]
  public partial Guid? JobId { get; set; }

  /// <summary>Where the file is in the upload.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(StateText), nameof(IsActive), nameof(IsDone), nameof(IsFailed))]
  public partial UploadState State { get; set; } = UploadState.Waiting;

  /// <summary>The result sentence, or <c>null</c> while it isn't finished.</summary>
  [ObservableProperty]
  public partial string? Message { get; set; }

  /// <summary><see cref="State"/> as a word for the list.</summary>
  public string StateText => Describe(State);

  /// <summary><c>true</c> while the file is waiting, uploading or being processed.</summary>
  public bool IsActive => State is UploadState.Waiting or UploadState.Uploading or UploadState.Processing;

  /// <summary><c>true</c> once the API has made the file's sheets.</summary>
  public bool IsDone => State == UploadState.Done;

  /// <summary><c>true</c> when the upload failed.</summary>
  public bool IsFailed => State == UploadState.Failed;

  /// <summary>Returns the word shown for a state.</summary>
  public static string Describe(UploadState state) => state switch
  {
    UploadState.Waiting => "Waiting",
    UploadState.Uploading => "Uploading...",
    UploadState.Processing => "Processing...",
    UploadState.Done => "Done",
    UploadState.Failed => "Failed",
    _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown upload state."),
  };
}