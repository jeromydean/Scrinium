using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// Settings → Document types (POC-5 slice 6): a Records manager keeps the list of document types, and for each the statuses its
/// documents can have, in order (WORK-1). The first is the status a new document of the type starts with.
/// </summary>
public sealed partial class DocumentTypeListViewModel : MetadataListPageViewModel
{
  /// <summary>The most statuses a type can have.</summary>
  public const int MaxStatuses = 20;

  /// <summary>The side panel's text while there are no statuses to add.</summary>
  public const string NoStatusesText = "No statuses yet; add them in Settings → Statuses.";

  /// <summary>The side panel's text while the type has no statuses.</summary>
  public const string NoneChosenText = "Documents of this type have no status.";

  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public DocumentTypeListViewModel(IScriniumApiClient apiClient, MetadataLists lists, TimeProvider timeProvider)
    : base(apiClient, lists, timeProvider)
  {
  }

  /// <inheritdoc />
  public override MetadataListKind Kind => MetadataListKind.DocumentTypes;

  /// <inheritdoc />
  public override string Noun => "document type";

  /// <summary>The type's statuses in the side panel, in order.</summary>
  public ObservableCollection<TypeStatusItem> EditStatuses { get; } = [];

  /// <summary>The active statuses the type doesn't have yet, by category and name.</summary>
  public ObservableCollection<StatusSummary> AddableStatuses { get; } = [];

  /// <summary><c>true</c> when the type has statuses.</summary>
  public bool HasStatuses => EditStatuses.Count > 0;

  /// <summary>What the side panel says under the statuses: why there are none, or <c>null</c>.</summary>
  public string? StatusesNote => HasStatuses ? null : AddableStatuses.Count == 0 ? NoStatusesText : NoneChosenText;

  /// <summary><c>true</c> when <see cref="StatusesNote"/> is set.</summary>
  public bool HasStatusesNote => StatusesNote is not null;

  /// <summary><c>true</c> when a status can be added.</summary>
  public bool CanAddStatus => AddableStatuses.Count > 0 && EditStatuses.Count < MaxStatuses;

  /// <summary>Adds a status at the end.</summary>
  [RelayCommand]
  private void AddStatus(StatusSummary? status)
  {
    if (status is not null && CanAddStatus && EditStatuses.All(s => s.Status.Id != status.Id))
    {
      SetStatuses([.. EditStatuses.Select(s => s.Status), status]);
    }
  }

  /// <summary>Takes a status off the type; documents that have it keep it.</summary>
  [RelayCommand]
  private void RemoveStatus(TypeStatusItem? item)
  {
    if (item is not null)
    {
      SetStatuses([.. EditStatuses.Where(s => s != item).Select(s => s.Status)]);
    }
  }

  /// <summary>Moves a status one place up.</summary>
  [RelayCommand]
  private void MoveStatusUp(TypeStatusItem? item) => Move(item, -1);

  /// <summary>Moves a status one place down.</summary>
  [RelayCommand]
  private void MoveStatusDown(TypeStatusItem? item) => Move(item, 1);

  /// <inheritdoc />
  protected override void OnEditorOpening(AdminListEntry? entry) =>
    SetStatuses([.. (entry?.StatusIds ?? []).Select(Lists.FindStatus).OfType<StatusSummary>()]);

  /// <inheritdoc />
  protected override ListEntryChange Complete(ListEntryChange change)
  {
    ArgumentNullException.ThrowIfNull(change);
    return change with { StatusIds = [.. EditStatuses.Select(s => s.Status.Id)] };
  }

  private void Move(TypeStatusItem? item, int by)
  {
    List<StatusSummary> statuses = [.. EditStatuses.Select(s => s.Status)];
    int from = item is null ? -1 : EditStatuses.IndexOf(item);
    int to = from + by;
    if (from >= 0 && to >= 0 && to < statuses.Count)
    {
      (statuses[from], statuses[to]) = (statuses[to], statuses[from]);
      SetStatuses(statuses);
    }
  }

  private void SetStatuses(List<StatusSummary> statuses)
  {
    EditStatuses.Clear();
    for (int i = 0; i < statuses.Count; i++)
    {
      EditStatuses.Add(new TypeStatusItem(statuses[i], i == 0, i == statuses.Count - 1));
    }

    FilterRows.Replace(AddableStatuses, Lists.Statuses.Where(s => !s.Archived && statuses.All(t => t.Id != s.Id)));
    OnPropertyChanged(nameof(HasStatuses));
    OnPropertyChanged(nameof(StatusesNote));
    OnPropertyChanged(nameof(HasStatusesNote));
    OnPropertyChanged(nameof(CanAddStatus));
  }
}