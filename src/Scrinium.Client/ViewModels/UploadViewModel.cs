using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Uploads;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// Uploads files chosen in the file picker or dropped on the window, one after another, and lists
/// each file's result.
/// </summary>
public sealed partial class UploadViewModel : ObservableObject
{
  /// <summary>Shown for a file the API accepted.</summary>
  public const string UploadedMessage = "Uploaded. It appears in search once it has been indexed.";

  /// <summary>Shown for a file that couldn't be opened.</summary>
  public const string UnreadableMessage = "The file can't be read.";

  /// <summary>Shown for files left over when an upload run was cancelled.</summary>
  public const string CancelledMessage = "Cancelled.";

  private readonly IScriniumApiClient _apiClient;
  private readonly IFilePicker _filePicker;

  // Each batch waits for the one before it, so files never upload in parallel, even when a drop
  // arrives while picked files are still uploading.
  private Task _lastBatch = Task.CompletedTask;
  private int _runningBatches;

  public UploadViewModel(IScriniumApiClient apiClient, IFilePicker filePicker)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(filePicker);
    _apiClient = apiClient;
    _filePicker = filePicker;
    Uploads.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasUploads));
  }

  /// <summary>Every file of this session, oldest first.</summary>
  public ObservableCollection<UploadItem> Uploads { get; } = [];

  /// <summary><c>true</c> once the list has a file.</summary>
  public bool HasUploads => Uploads.Count > 0;

  /// <summary><c>true</c> while files are uploading or waiting to.</summary>
  [ObservableProperty]
  public partial bool IsUploading { get; private set; }

  /// <summary>Whether the uploads pane is open. It starts open; the user can collapse it.</summary>
  [ObservableProperty]
  public partial bool IsPaneOpen { get; set; } = true;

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

    List<(UploadItem Item, IUploadSource Source)> batch = new(files.Count);
    foreach (IUploadSource file in files)
    {
      UploadItem item = new(file.Name);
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
      using (Stream content = await source.OpenReadAsync(ct))
      {
        await _apiClient.UploadAsync(content, source.Name, check.ContentType, ct);
      }

      item.Message = UploadedMessage;
      item.State = UploadState.Done;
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