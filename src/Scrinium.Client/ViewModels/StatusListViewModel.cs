using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// Settings → Statuses (WORK-1): a Records manager keeps the one list of statuses that the document types pick from. Each status
/// is in one of four categories.
/// </summary>
public sealed partial class StatusListViewModel : MetadataListPageViewModel
{
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public StatusListViewModel(IScriniumApiClient apiClient, MetadataLists lists, TimeProvider timeProvider)
    : base(apiClient, lists, timeProvider)
  {
    EditCategory = Categories[0];
  }

  /// <inheritdoc />
  public override MetadataListKind Kind => MetadataListKind.Statuses;

  /// <inheritdoc />
  public override string Noun => "status";

  /// <inheritdoc />
  protected override string NounPlural => "statuses";

  /// <summary>The categories to choose from.</summary>
  public IReadOnlyList<StatusCategoryChoice> Categories { get; } = StatusCategoryChoice.All;

  /// <summary>The category chosen in the side panel.</summary>
  [ObservableProperty]
  public partial StatusCategoryChoice EditCategory { get; set; }

  /// <inheritdoc />
  protected override void OnEditorOpening(AdminListEntry? entry) =>
    EditCategory = Categories.FirstOrDefault(c => c.Category == entry?.Category) ?? Categories[0];

  /// <inheritdoc />
  protected override ListEntryChange Complete(ListEntryChange change)
  {
    ArgumentNullException.ThrowIfNull(change);
    return change with { Category = EditCategory.Category };
  }

  /// <inheritdoc />
  protected override IEnumerable<AdminListEntry> Sort(IEnumerable<AdminListEntry> entries) =>
    entries.OrderBy(e => StatusCategories.Order(e.Category)).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase);
}