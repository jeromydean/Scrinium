using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;
using Scrinium.Client.Inspecting;
using Scrinium.Client.Processing;

namespace Scrinium.Client.ViewModels;

/// <summary>One upload in the Processing screen's list (UI-20). <see cref="Update"/> keeps the row when the list is refreshed.</summary>
public sealed partial class UploadRowViewModel : ObservableObject
{
  public UploadRowViewModel(UploadEntry entry)
  {
    ArgumentNullException.ThrowIfNull(entry);
    Entry = entry;
  }

  /// <summary>The upload as the API last listed it.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(
    nameof(FileName), nameof(TypeLabel), nameof(SizeText), nameof(UploadedByText), nameof(Stages), nameof(StatusText),
    nameof(IsProcessing), nameof(IsFailed), nameof(IsSearchable), nameof(CanRetry))]
  public partial UploadEntry Entry { get; private set; }

  /// <summary>The upload's job.</summary>
  public Guid JobId => Entry.JobId;

  /// <summary>The file's name.</summary>
  public string FileName => Entry.DisplayFileName;

  /// <summary>The type badge, e.g. "PDF".</summary>
  public string TypeLabel => UploadText.TypeLabel(Entry.ContentType);

  /// <summary>"2.4 MB".</summary>
  public string SizeText => InspectorFormat.Size(Entry.SizeBytes);

  /// <summary>"You" or "Someone else".</summary>
  public string UploadedByText => UploadText.UploadedBy(Entry.UploadedBy);

  /// <summary>The stage chips.</summary>
  public IReadOnlyList<StageChipItem> Stages => Entry.Stages.Select(s => new StageChipItem(UploadText.Chip(s, Entry.Progress), s.State)).ToList();

  /// <summary>What the upload is doing, "Searchable", or why it failed.</summary>
  public string StatusText => UploadText.Status(Entry);

  /// <summary><c>true</c> while it is processed.</summary>
  public bool IsProcessing => Entry.State == UploadEntry.ProcessingState;

  /// <summary><c>true</c> when it failed.</summary>
  public bool IsFailed => Entry.State == UploadEntry.FailedState;

  /// <summary><c>true</c> once it is searchable.</summary>
  public bool IsSearchable => Entry.State == UploadEntry.ReadyState && Entry.Indexed;

  /// <summary><c>true</c> when Retry is offered: the user's own failed upload, not being retried right now.</summary>
  public bool CanRetry => Entry.CanRetry && !IsRetrying;

  /// <summary><c>true</c> while a retry is being asked for.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(CanRetry))]
  public partial bool IsRetrying { get; set; }

  /// <summary>Why the last retry was refused, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasRetryError))]
  public partial string? RetryError { get; set; }

  /// <summary><c>true</c> when <see cref="RetryError"/> is set.</summary>
  public bool HasRetryError => RetryError is not null;

  /// <summary>The type and tags this session gave the upload from the strip (POC-5), or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasGiven))]
  public partial UploadGiven? Given { get; set; }

  /// <summary><c>true</c> when <see cref="Given"/> has a type or a tag.</summary>
  public bool HasGiven => Given is { IsEmpty: false };

  /// <summary>Shows what the API now says about the upload.</summary>
  /// <exception cref="ArgumentException"><paramref name="entry"/> is another upload.</exception>
  public void Update(UploadEntry entry)
  {
    ArgumentNullException.ThrowIfNull(entry);
    if (entry.JobId != Entry.JobId)
    {
      throw new ArgumentException("The entry is another upload.", nameof(entry));
    }

    if (entry != Entry)
    {
      Entry = entry;
    }
  }
}