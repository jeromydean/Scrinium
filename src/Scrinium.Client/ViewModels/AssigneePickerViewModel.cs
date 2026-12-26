using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The list to choose whom a document is assigned to (WORK-1), used in Details and in the selection bar: "Assign to me" first,
/// "Nobody" when there is someone to take away, then the people and groups whose name has the typed text.
/// </summary>
public sealed partial class AssigneePickerViewModel : ObservableObject, IDisposable
{
  /// <summary>How many people and groups are listed.</summary>
  public const int Limit = 20;

  /// <summary>The note when nobody has the typed name.</summary>
  public const string NoMatchText = "No match.";

  /// <summary>How long typing must pause before the server is asked.</summary>
  public static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(250);

  private readonly Func<string, CancellationToken, Task<IReadOnlyList<BundleAssignee>>> _search;
  private readonly Func<AssigneeChoice, Task> _choose;
  private readonly TimeProvider _timeProvider;
  private CancellationTokenSource _cancellation = new();
  private bool _offersNobody;
  private bool _showsAccess;
  private bool _opening;

  /// <summary>Creates the picker.</summary>
  /// <param name="search">Finds people and groups by a part of their name.</param>
  /// <param name="choose">Assigns the document or documents.</param>
  /// <param name="timeProvider">The clock of <see cref="SearchDelay"/>.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public AssigneePickerViewModel(Func<string, CancellationToken, Task<IReadOnlyList<BundleAssignee>>> search, Func<AssigneeChoice, Task> choose, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(search);
    ArgumentNullException.ThrowIfNull(choose);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _search = search;
    _choose = choose;
    _timeProvider = timeProvider;
  }

  /// <summary>The entries shown.</summary>
  public ObservableCollection<AssigneeChoice> Choices { get; } = [];

  /// <summary>The typed text.</summary>
  [ObservableProperty]
  public partial string FilterText { get; set; } = string.Empty;

  /// <summary><c>true</c> while the server is asked.</summary>
  [ObservableProperty]
  public partial bool IsLoading { get; private set; }

  /// <summary>"No match.", or why the names couldn't be loaded; <c>null</c> for nothing to say.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasNote))]
  public partial string? Note { get; private set; }

  /// <summary><c>true</c> when <see cref="Note"/> is set.</summary>
  public bool HasNote => Note is not null;

  /// <summary>The search last started; for tests.</summary>
  public Task PendingSearch { get; private set; } = Task.CompletedTask;

  /// <summary>Empties the text and loads the first names.</summary>
  /// <param name="offersNobody">Whether there is an assignee to take away.</param>
  /// <param name="showsAccess">Whether to say who may not be able to open the document (not for several documents).</param>
  public Task OpenAsync(bool offersNobody, bool showsAccess)
  {
    _offersNobody = offersNobody;
    _showsAccess = showsAccess;
    _opening = true;
    FilterText = string.Empty;
    _opening = false;
    Choices.Clear();
    return StartSearch(TimeSpan.Zero);
  }

  /// <summary>Stops the search on its way.</summary>
  public void Dispose()
  {
    _cancellation.Cancel();
    _cancellation.Dispose();
  }

  /// <summary>Enter in the text box: takes the first person or group that matches; an empty box does nothing.</summary>
  [RelayCommand]
  private async Task CommitAsync()
  {
    if (string.IsNullOrWhiteSpace(FilterText))
    {
      return;
    }

    // Enter right after typing: the names of what was typed count, not the ones still shown.
    await PendingSearch;
    await ChooseAsync(Choices.FirstOrDefault(c => c.Id is not null));
  }

  /// <summary>Takes an entry.</summary>
  [RelayCommand]
  private Task ChooseAsync(AssigneeChoice? choice) => choice is null ? Task.CompletedTask : _choose(choice);

  partial void OnFilterTextChanged(string value)
  {
    if (!_opening)
    {
      _ = StartSearch(SearchDelay);
    }
  }

  private Task StartSearch(TimeSpan delay)
  {
    _cancellation.Cancel();
    _cancellation.Dispose();
    _cancellation = new CancellationTokenSource();
    PendingSearch = SearchAsync(FilterText.Trim(), delay, _cancellation.Token);
    return PendingSearch;
  }

  private async Task SearchAsync(string text, TimeSpan delay, CancellationToken ct)
  {
    IsLoading = true;
    try
    {
      if (delay > TimeSpan.Zero)
      {
        await Task.Delay(delay, _timeProvider, ct);
      }

      // A mocked client without an answer gives null.
      IReadOnlyList<BundleAssignee> found = await _search(text, ct) ?? [];
      ct.ThrowIfCancellationRequested();
      Show(found, text);
    }
    catch (ScriniumApiException ex) when (!ct.IsCancellationRequested)
    {
      Choices.Clear();
      Note = ex.Message;
    }
    catch (ScriniumApiException)
    {
      // Replaced by a newer search.
    }
    catch (OperationCanceledException)
    {
      // Replaced by a newer search, or closed.
    }
    finally
    {
      if (!ct.IsCancellationRequested)
      {
        IsLoading = false;
      }
    }
  }

  private void Show(IReadOnlyList<BundleAssignee> found, string text)
  {
    List<AssigneeChoice> choices = [.. found.OrderBy(a => a.IsMe ? 0 : 1).Select(a => AssigneeChoice.From(a, _showsAccess))];
    if (_offersNobody && text.Length == 0)
    {
      choices.Insert(choices.Count > 0 && choices[0].IsMe ? 1 : 0, AssigneeChoice.Nobody);
    }

    Choices.Clear();
    foreach (AssigneeChoice choice in choices)
    {
      Choices.Add(choice);
    }

    Note = choices.Count == 0 ? NoMatchText : null;
  }
}