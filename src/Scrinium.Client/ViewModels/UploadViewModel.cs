using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Processing;
using Scrinium.Client.Uploads;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// Uploads files chosen in the file picker or dropped on the window, one after another, and lists
/// each file's result. After the API accepts a file it asks how processing goes (every
/// <see cref="FastPollInterval"/> for the first <see cref="FastPollPeriod"/>, then every
/// <see cref="SlowPollInterval"/>) until the sheets are made or processing failed; the next file
/// is sent meanwhile.
/// </summary>
public sealed partial class UploadViewModel : ObservableObject, IDisposable
{
  /// <summary>Shown for a file whose sheets the API has made.</summary>
  public const string UploadedMessage = "Uploaded. It appears in search once it has been indexed.";

  /// <summary>Shown when processing failed and the server gave no reason.</summary>
  public const string ProcessingFailedMessage = "Processing failed.";

  /// <summary>Shown when the server no longer knows the upload, or the user may no longer see it (404).</summary>
  public const string NoLongerAvailableMessage = "The upload is no longer available.";

  /// <summary>Shown for a file still being processed when the user signed out.</summary>
  public const string PollingStoppedMessage = "Uploaded. Processing goes on after sign-out; it appears in search once it is done.";

  /// <summary>How often processing is checked at first.</summary>
  public static readonly TimeSpan FastPollInterval = TimeSpan.FromSeconds(1);

  /// <summary>How long after the upload processing is checked every <see cref="FastPollInterval"/>.</summary>
  public static readonly TimeSpan FastPollPeriod = TimeSpan.FromSeconds(10);

  /// <summary>How often processing is checked after <see cref="FastPollPeriod"/>.</summary>
  public static readonly TimeSpan SlowPollInterval = TimeSpan.FromSeconds(5);

  /// <summary>Shown for a file that couldn't be opened.</summary>
  public const string UnreadableMessage = "The file can't be read.";

  /// <summary>Shown for files left over when an upload run was cancelled.</summary>
  public const string CancelledMessage = "Cancelled.";

  private readonly IScriniumApiClient _apiClient;
  private readonly IFilePicker _filePicker;
  private readonly TimeProvider _timeProvider;

  // What each accepted upload of this session was given (POC-5), for its row and timeline.
  private readonly Dictionary<Guid, UploadGiven> _givenByJob = [];

  // Cancelled by StopPolling (sign-out); replaced so later uploads poll again.
  private CancellationTokenSource _polling = new();

  // Each batch waits for the one before it, so files never upload in parallel, even when a drop
  // arrives while picked files are still uploading.
  private Task _lastBatch = Task.CompletedTask;
  private int _runningBatches;

  public UploadViewModel(IScriniumApiClient apiClient, IFilePicker filePicker, TimeProvider timeProvider, UploadChoiceViewModel choice)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(filePicker);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(choice);
    _apiClient = apiClient;
    _filePicker = filePicker;
    _timeProvider = timeProvider;
    Choice = choice;
    Uploads.CollectionChanged += (_, _) =>
    {
      OnPropertyChanged(nameof(HasUploads));
      OnActiveCountChanged();
    };
  }

  /// <summary>Raised on the UI thread when the API accepted a file (<see cref="UploadItem.JobId"/> is set), so lists of uploads can refresh (UI-20).</summary>
  public event EventHandler<UploadItem>? Accepted;

  /// <summary>Raised on the UI thread when an accepted file's processing finished, ready or failed (UI-29 refreshes the index status).</summary>
  public event EventHandler<UploadItem>? Finished;

  /// <summary>The "These uploads get" strip: the type and tags every file dropped or picked gets while they are set (POC-5).</summary>
  public UploadChoiceViewModel Choice { get; }

  /// <summary>Returns what this session's upload with <paramref name="jobId"/> was given, or <c>null</c> when it got nothing or isn't this session's.</summary>
  public UploadGiven? GivenFor(Guid jobId) => _givenByJob.GetValueOrDefault(jobId);

  /// <summary>Every file of this session, oldest first.</summary>
  public ObservableCollection<UploadItem> Uploads { get; } = [];

  /// <summary><c>true</c> once the list has a file.</summary>
  public bool HasUploads => Uploads.Count > 0;

  /// <summary>The number of files not finished yet: waiting, uploading or being processed.</summary>
  public int ActiveCount => Uploads.Count(u => u.IsActive);

  /// <summary><c>true</c> while <see cref="ActiveCount"/> is above zero.</summary>
  public bool HasActiveUploads => ActiveCount > 0;

  /// <summary>The status bar's text for <see cref="ActiveCount"/>, e.g. "2 uploading".</summary>
  public string ActiveText => string.Create(CultureInfo.InvariantCulture, $"{ActiveCount} uploading");

  /// <summary><c>true</c> while files are uploading or waiting to.</summary>
  [ObservableProperty]
  public partial bool IsUploading { get; private set; }

  /// <summary>
  /// Stops checking files that are still being processed (on sign-out). They are shown as uploaded
  /// with <see cref="PollingStoppedMessage"/>; the server goes on processing them.
  /// </summary>
  public void StopPolling()
  {
    CancellationTokenSource stopped = _polling;
    _polling = new CancellationTokenSource();
    stopped.Cancel();
    stopped.Dispose();
  }

  /// <summary>Stops checking files that are still being processed (the window closed).</summary>
  public void Dispose()
  {
    _polling.Cancel();
    _polling.Dispose();
  }

  [RelayCommand]
  private async Task PickAndUploadAsync(CancellationToken ct)
  {
    IReadOnlyList<IUploadSource> files = await _filePicker.PickFilesAsync(ct);
    await EnqueueAsync(files, ct);
  }

  // Allowed while another batch runs: the dropped files queue behind it. No CancellationToken on
  // purpose: the toolkit cancels the previous run's token when a concurrent command runs again.
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task UploadFilesAsync(IReadOnlyList<IUploadSource>? files) => EnqueueAsync(files ?? [], CancellationToken.None);

  private Task EnqueueAsync(IReadOnlyList<IUploadSource> files, CancellationToken ct)
  {
    if (files.Count == 0)
    {
      return Task.CompletedTask;
    }

    // The strip's choice when the files arrive applies to all of them, even if it changes while they upload.
    UploadChoice choice = Choice.Choice;
    UploadGiven given = Choice.Given;
    List<(UploadItem Item, IUploadSource Source)> batch = new(files.Count);
    foreach (IUploadSource file in files)
    {
      UploadItem item = new(file.Name) { Choice = choice, Given = given };
      item.PropertyChanged += OnItemPropertyChanged;
      Uploads.Add(item);
      batch.Add((item, file));
    }

    _runningBatches++;
    IsUploading = true;
    Task run = RunBatchAsync(_lastBatch, batch, ct);
    _lastBatch = run;
    return run;
  }

  private async Task RunBatchAsync(Task previous, List<(UploadItem Item, IUploadSource Source)> batch, CancellationToken ct)
  {
    try
    {
      // Never faults: every failure is caught per file below.
      await previous;
      for (int i = 0; i < batch.Count; i++)
      {
        if (ct.IsCancellationRequested)
        {
          MarkCancelled(batch, i);
          return;
        }

        try
        {
          await UploadOneAsync(batch[i].Item, batch[i].Source, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
          MarkCancelled(batch, i);
          return;
        }
      }
    }
    finally
    {
      _runningBatches--;
      IsUploading = _runningBatches > 0;
    }
  }

  private async Task UploadOneAsync(UploadItem item, IUploadSource source, CancellationToken ct)
  {
    UploadFileCheck check = UploadFileRules.Check(source.Name, source.Length);
    if (check.ContentType is null)
    {
      Fail(item, check.Error ?? UploadFileRules.WrongTypeMessage);
      return;
    }

    item.State = UploadState.Uploading;
    try
    {
      UploadAccepted accepted;
      using (Stream content = await source.OpenReadAsync(ct))
      {
        accepted = await _apiClient.UploadAsync(content, source.Name, check.ContentType, item.Choice, ct);
      }

      if (!item.Given.IsEmpty)
      {
        _givenByJob[accepted.JobId] = item.Given;
      }

      item.JobId = accepted.JobId;
      item.State = UploadState.Processing;
      Accepted?.Invoke(this, item);
      // Not awaited: the next file is sent while this one is processed. Never faults.
      _ = PollAsync(item, accepted.JobId, _polling.Token);
    }
    catch (ScriniumApiException ex)
    {
      Fail(item, ex.Message);
    }
    catch (IOException)
    {
      Fail(item, UnreadableMessage);
    }
    catch (UnauthorizedAccessException)
    {
      Fail(item, UnreadableMessage);
    }
  }

  private async Task PollAsync(UploadItem item, Guid jobId, CancellationToken ct)
  {
    long started = _timeProvider.GetTimestamp();
    try
    {
      while (true)
      {
        TimeSpan interval = _timeProvider.GetElapsedTime(started) < FastPollPeriod ? FastPollInterval : SlowPollInterval;
        await Task.Delay(interval, _timeProvider, ct);

        UploadStatus status;
        try
        {
          status = await _apiClient.GetUploadStatusAsync(jobId, ct);
        }
        catch (ScriniumApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
          Fail(item, NoLongerAvailableMessage);
          return;
        }
        catch (ScriniumApiException)
        {
          // Unreachable, a timeout or a server error: ask again at the next interval.
          continue;
        }

        switch (status.State)
        {
          case UploadProcessingState.Ready:
            item.Message = UploadedMessage;
            item.State = UploadState.Done;
            Finished?.Invoke(this, item);
            return;
          case UploadProcessingState.Failed:
            Fail(item, status.Error ?? ProcessingFailedMessage);
            Finished?.Invoke(this, item);
            return;
          default:
            break;
        }
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      item.Message = PollingStoppedMessage;
      item.State = UploadState.Done;
    }
  }

  private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(UploadItem.IsActive))
    {
      OnActiveCountChanged();
    }
  }

  private void OnActiveCountChanged()
  {
    OnPropertyChanged(nameof(ActiveCount));
    OnPropertyChanged(nameof(HasActiveUploads));
    OnPropertyChanged(nameof(ActiveText));
  }

  private static void MarkCancelled(List<(UploadItem Item, IUploadSource Source)> batch, int from)
  {
    for (int i = from; i < batch.Count; i++)
    {
      Fail(batch[i].Item, CancelledMessage);
    }
  }

  private static void Fail(UploadItem item, string message)
  {
    item.Message = message;
    item.State = UploadState.Failed;
  }
}