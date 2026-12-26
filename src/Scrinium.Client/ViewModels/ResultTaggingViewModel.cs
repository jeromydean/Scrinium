using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The tag picker of one result (T in the results, UI-31), without opening the document. It offers the tags the server
/// lets the user add to that document and stays open for more: each picked tag is sent at once through
/// <see cref="BulkEditViewModel"/>, which shows the result and offers Undo, and the text box is empty for the next one
/// before the answer arrives. An Access tag closes the picker while its notice asks, and opens it again after the change.
/// </summary>
public sealed partial class ResultTaggingViewModel : ObservableObject
{
  private readonly IScriniumApiClient _apiClient;
  private readonly MetadataLists _lists;
  private readonly BulkEditViewModel _changes;
  private SearchResultItem? _row;
  private List<TagSummary> _offered = [];
  private bool _canCreate;

  // Bumped by every opening and by Close; an answer for an older one is dropped.
  private int _generation;

  /// <summary>Creates the picker, closed.</summary>
  /// <param name="apiClient">The API client.</param>
  /// <param name="lists">The tag lists.</param>
  /// <param name="changes">Makes the changes and shows their result.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public ResultTaggingViewModel(IScriniumApiClient apiClient, MetadataLists lists, BulkEditViewModel changes)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(lists);
    ArgumentNullException.ThrowIfNull(changes);
    _apiClient = apiClient;
    _lists = lists;
    _changes = changes;
    TagPicker = new TagPickerViewModel(apiClient, PickAsync, () => _lists.LoadAsync(), CloseAsync);
  }

  /// <summary><c>true</c> while the picker is open.</summary>
  [ObservableProperty]
  public partial bool IsOpen { get; set; }

  /// <summary>The picker's heading, e.g. Tag “Lease”.</summary>
  [ObservableProperty]
  public partial string Heading { get; private set; } = string.Empty;

  /// <summary>The text box, the matching tags and Create "…".</summary>
  public TagPickerViewModel TagPicker { get; }

  /// <summary>The change sent last, for tests.</summary>
  public Task PendingChange { get; private set; } = Task.CompletedTask;

  /// <summary>Opens the picker for a result, or shows why no tag can be added to it.</summary>
  /// <param name="row">The result.</param>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private async Task OpenAsync(SearchResultItem? row)
  {
    if (row is null)
    {
      return;
    }

    int generation = ++_generation;
    IsOpen = false;
    try
    {
      AddableTags? answer = await _apiClient.GetAddableTagsAsync(row.BundleId, CancellationToken.None);
      if (generation != _generation || answer is null)
      {
        // Another result was asked for since, or a mocked client without an answer gave null.
        return;
      }

      if (answer.Tags.Count == 0 && !answer.CanCreate)
      {
        _changes.ShowProblem(DescribeReason(answer.Reason));
        return;
      }

      _row = row;
      _offered = [.. answer.Tags];
      _canCreate = answer.CanCreate;
      Heading = string.Format(CultureInfo.InvariantCulture, "Tag \u201C{0}\u201D", row.Title);
      TagPicker.Reset(_offered, _lists.Tags, _canCreate);
      IsOpen = true;
    }
    catch (ScriniumApiException ex) when (generation == _generation)
    {
      _changes.ShowProblem(ex.Message);
    }
    catch (ScriniumApiException)
    {
      // Another result was asked for since; this error doesn't matter.
    }
  }

  /// <summary>Closes the picker and drops an opening still on its way (Esc, a new search, signing out).</summary>
  [RelayCommand]
  public void Close()
  {
    _generation++;
    IsOpen = false;
  }

  /// <summary>Returns the text for why no tag can be added.</summary>
  /// <param name="reason">One of <see cref="AddableTags"/>' reasons.</param>
  public static string DescribeReason(string? reason) => reason switch
  {
    AddableTags.NoTags => DocumentPropertiesViewModel.NoTagsReason,
    AddableTags.AllApplied => DocumentPropertiesViewModel.AllAppliedReason,
    _ => DocumentPropertiesViewModel.ReadOnlyReason,
  };

  private Task CloseAsync()
  {
    Close();
    return Task.CompletedTask;
  }

  // Doesn't wait for the server: the box is ready for the next tag at once.
  private Task PickAsync(TagSummary tag)
  {
    if (_row is not { } row)
    {
      return Task.CompletedTask;
    }

    _offered.RemoveAll(t => t.Id == tag.Id);
    TagPicker.Reset(_offered, _lists.Tags.Append(tag), _canCreate);
    if (tag.IsAccess)
    {
      Close();
      PendingChange = AddAccessTagAsync(row, tag, _generation);
    }
    else
    {
      PendingChange = _changes.AddTagAsync([row], tag);
    }

    return Task.CompletedTask;
  }

  // The change may alter what the user may still add, so the picker asks again before it opens.
  private async Task AddAccessTagAsync(SearchResultItem row, TagSummary tag, int generation)
  {
    if (await _changes.AddTagAsync([row], tag) && generation == _generation && !_changes.HasFailures)
    {
      await OpenAsync(row);
    }
  }
}