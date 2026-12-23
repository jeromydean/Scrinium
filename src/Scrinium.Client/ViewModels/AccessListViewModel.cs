using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The inspector's access list (SEC-1), for people with Manage: who has which level on the document, and
/// adding, changing and removing entries. Every change is sent at once as the whole list
/// (<c>PUT /api/bundles/{id}/access</c>), and the list shows what the API answers.
/// </summary>
public sealed partial class AccessListViewModel : ObservableObject
{
  /// <summary>How many people and groups a search shows.</summary>
  public const int SearchLimit = 20;

  private readonly IScriniumApiClient _apiClient;

  /// <summary>Creates the list.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="apiClient"/> is null.</exception>
  public AccessListViewModel(IScriniumApiClient apiClient, Guid bundleId)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    _apiClient = apiClient;
    BundleId = bundleId;
  }

  /// <summary>The document.</summary>
  public Guid BundleId { get; }

  /// <summary>The entries, oldest first.</summary>
  public ObservableCollection<AccessEntryItem> Entries { get; } = [];

  /// <summary>The people and groups the last search found.</summary>
  public ObservableCollection<PrincipalSummary> SearchResults { get; } = [];

  /// <summary><c>true</c> once the entries arrived.</summary>
  [ObservableProperty]
  public partial bool IsLoaded { get; private set; }

  /// <summary><c>true</c> while a call runs.</summary>
  [ObservableProperty]
  public partial bool IsBusy { get; private set; }

  /// <summary>Why the last call failed, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasError))]
  public partial string? Error { get; private set; }

  /// <summary><c>true</c> when <see cref="Error"/> is set.</summary>
  public bool HasError => Error is not null;

  /// <summary>What to search people and groups for.</summary>
  [ObservableProperty]
  public partial string SearchText { get; set; } = string.Empty;

  /// <summary>A provider group id to add, for a group nobody has signed in with yet.</summary>
  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(AddGroupByIdCommand))]
  public partial string GroupIdText { get; set; } = string.Empty;

  /// <summary>
  /// The shown entries counted by kind, or <c>null</c> before the list is loaded; it follows every saved
  /// change, so the inspector's summary sentence can too.
  /// </summary>
  [ObservableProperty]
  public partial AccessSummary? Summary { get; private set; }

  /// <summary>Loads the entries.</summary>
  public Task LoadAsync() => RunAsync(async ct => Show(await _apiClient.GetBundleAccessAsync(BundleId, ct)));

  /// <summary>Searches people and groups for <see cref="SearchText"/>.</summary>
  [RelayCommand]
  private Task SearchAsync() => RunAsync(async ct =>
  {
    IReadOnlyList<PrincipalSummary> found = await _apiClient.SearchPrincipalsAsync(SearchText.Trim(), SearchLimit, ct);
    SearchResults.Clear();
    foreach (PrincipalSummary principal in found.Where(p => Entries.All(e => e.PrincipalId != p.Id)))
    {
      SearchResults.Add(principal);
    }
  });

  /// <summary>Gives a found person or group Read.</summary>
  [RelayCommand]
  private Task AddAsync(PrincipalSummary? principal)
  {
    if (principal is null || Entries.Any(e => e.PrincipalId == principal.Id))
    {
      return Task.CompletedTask;
    }

    SearchResults.Remove(principal);
    return SaveAsync([.. Changes(), new AccessChange(principal.Id, AccessLevels.Read)], []);
  }

  /// <summary>Registers the group <see cref="GroupIdText"/> and gives it Read.</summary>
  [RelayCommand(CanExecute = nameof(CanAddGroupById))]
  private Task AddGroupByIdAsync() => RunAsync(async ct =>
  {
    PrincipalSummary group = await _apiClient.RegisterGroupAsync(GroupIdText.Trim(), ct);
    GroupIdText = string.Empty;
    if (Entries.All(e => e.PrincipalId != group.Id))
    {
      Show(await _apiClient.UpdateBundleAccessAsync(BundleId, [.. Changes(), new AccessChange(group.Id, AccessLevels.Read)], [], ct));
    }
  });

  /// <summary>Removes an entry; the last Manage entry can't be removed.</summary>
  [RelayCommand]
  private Task RemoveAsync(AccessEntryItem? item)
  {
    if (item is null || item.IsLastManage)
    {
      return Task.CompletedTask;
    }

    // An entry someone set goes by leaving it out; an upload default must be named.
    List<Guid> remove = item.Entry.Source == BundleAccessEntry.PersonSource ? [] : [item.PrincipalId];
    return SaveAsync(Changes().Where(c => c.PrincipalId != item.PrincipalId).ToList(), remove);
  }

  private bool CanAddGroupById() => !string.IsNullOrWhiteSpace(GroupIdText);

  private void OnLevelChanged(AccessEntryItem item) => _ = SaveAsync(Changes(), []);

  private List<AccessChange> Changes() => Entries.Select(e => new AccessChange(e.PrincipalId, e.Level)).ToList();

  private Task SaveAsync(IReadOnlyList<AccessChange> entries, IReadOnlyList<Guid> remove) =>
    RunAsync(async ct => Show(await _apiClient.UpdateBundleAccessAsync(BundleId, entries, remove, ct)));

  // On a failure the list is loaded again, so it shows what the API holds (a refused level change springs back).
  private async Task RunAsync(Func<CancellationToken, Task> call)
  {
    Error = null;
    IsBusy = true;
    try
    {
      await call(CancellationToken.None);
    }
    catch (ScriniumApiException ex)
    {
      Error = ex.Message;
      await ReloadQuietlyAsync();
    }
    finally
    {
      IsBusy = false;
    }
  }

  private async Task ReloadQuietlyAsync()
  {
    try
    {
      Show(await _apiClient.GetBundleAccessAsync(BundleId, CancellationToken.None));
    }
    catch (ScriniumApiException)
    {
      // The first error is the one shown.
    }
  }

  private void Show(BundleAccess? access)
  {
    // A mocked client without an answer gives null.
    if (access is null)
    {
      return;
    }

    int manageCount = access.Entries.Count(e => e.Level == AccessLevels.Manage);
    Entries.Clear();
    foreach (BundleAccessEntry entry in access.Entries)
    {
      Entries.Add(new AccessEntryItem(entry, manageCount == 1 && entry.Level == AccessLevels.Manage, OnLevelChanged));
    }

    int people = access.Entries.Count(e => e.Kind == BundleAccessEntry.UserKind);
    int groups = access.Entries.Count(e => e.Kind == BundleAccessEntry.GroupKind);
    int roles = access.Entries.Count(e => e.Kind == BundleAccessEntry.RoleKind);
    Summary = new AccessSummary(people, groups, roles, access.Entries.Count - people - groups - roles);
    IsLoaded = true;
  }
}