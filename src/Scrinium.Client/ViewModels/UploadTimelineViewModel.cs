using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;
using Scrinium.Client.Processing;

namespace Scrinium.Client.ViewModels;

/// <summary>The selected upload's side panel on the Processing screen: its facts, progress and timeline (UI-20).</summary>
public sealed partial class UploadTimelineViewModel : ObservableObject
{
  private readonly TimeZoneInfo _zone;

  public UploadTimelineViewModel(TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(zone);
    _zone = zone;
  }

  /// <summary>The upload and its events, or <c>null</c> while none is selected or loaded.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(
    nameof(HasUpload), nameof(Title), nameof(Summary), nameof(StepText), nameof(HasProgress), nameof(ProgressPercent),
    nameof(Entries), nameof(CanOpen), nameof(CanRetry), nameof(IsFailed), nameof(ErrorText))]
  public partial UploadDetails? Details { get; private set; }

  /// <summary>The type and tags this session gave the upload (POC-5), or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasGiven))]
  public partial UploadGiven? Given { get; set; }

  /// <summary><c>true</c> when <see cref="Given"/> has a type or a tag.</summary>
  public bool HasGiven => Given is { IsEmpty: false };

  /// <summary>Why the details could not be loaded, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasLoadError))]
  public partial string? LoadError { get; private set; }

  /// <summary><c>true</c> when <see cref="LoadError"/> is set.</summary>
  public bool HasLoadError => LoadError is not null;

  /// <summary><c>true</c> while an upload is shown.</summary>
  public bool HasUpload => Details is not null;

  /// <summary>The file's name.</summary>
  public string? Title => Details?.Upload.DisplayFileName;

  /// <summary>"48.2 MB · 38 pages · document 10452 · uploaded by you, 22 Dec 2026 14:06".</summary>
  public string? Summary => Details is { } d ? UploadText.Summary(d.Upload, _zone) : null;

  /// <summary>What it is doing now, "Searchable", or why it failed.</summary>
  public string? StepText => Details is { } d ? UploadText.Status(d.Upload) : null;

  /// <summary><c>true</c> while a stage reports pages (the progress bar shows).</summary>
  public bool HasProgress => Details?.Upload is { State: UploadEntry.ProcessingState, Progress.Total: > 0 };

  /// <summary>Pages done of the current stage, 0 to 100.</summary>
  public double ProgressPercent => Details?.Upload.Progress is { Total: > 0 } p ? Math.Clamp(100d * p.Done / p.Total, 0, 100) : 0;

  /// <summary>The timeline's lines.</summary>
  public IReadOnlyList<TimelineEntry> Entries => Details is { } d ? UploadTimeline.For(d, _zone) : [];

  /// <summary><c>true</c> when the document can be opened: it is done, its bundle exists and the caller may read it.</summary>
  public bool CanOpen => Details?.Upload is { State: UploadEntry.ReadyState, DocumentNumber: not null, CanRead: true };

  /// <summary><c>true</c> when the user may retry it.</summary>
  public bool CanRetry => Details?.Upload.CanRetry == true;

  /// <summary><c>true</c> when it failed.</summary>
  public bool IsFailed => Details?.Upload.State == UploadEntry.FailedState;

  /// <summary>Why it failed; <c>null</c> otherwise.</summary>
  public string? ErrorText => IsFailed ? StepText : null;

  /// <summary>Shows <paramref name="details"/>.</summary>
  public void Show(UploadDetails details)
  {
    ArgumentNullException.ThrowIfNull(details);
    LoadError = null;
    if (details != Details)
    {
      Details = details;
    }
  }

  /// <summary>Says the details could not be loaded; what was shown stays.</summary>
  public void ShowError(string message)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(message);
    LoadError = message;
  }

  /// <summary>Shows nothing.</summary>
  public void Clear()
  {
    Details = null;
    LoadError = null;
    Given = null;
  }
}