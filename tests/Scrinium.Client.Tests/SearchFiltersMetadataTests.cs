using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5's document type and tag filters in the filter panel.
public sealed class SearchFiltersMetadataTests
{
  private static readonly DateOnly Today = new(2026, 12, 23);
  private static readonly DocumentTypeSummary Contract = new(Guid.NewGuid(), "Contract", null, false);
  private static readonly DocumentTypeSummary Memo = new(Guid.NewGuid(), "Memo", null, true);
  private static readonly TagSummary Finance = new(Guid.NewGuid(), "Finance", "teal", null, false);
  private static readonly TagSummary Legal = new(Guid.NewGuid(), "Legal", "purple", null, false);
  private static readonly TagSummary Old = new(Guid.NewGuid(), "Old", "red", null, true);

  [Fact]
  public void SetLists_ActiveAndArchived_ShowsNoTypeAndActiveEntriesOnly()
  {
    SearchFiltersViewModel filters = Filters();

    // POC-6: "No type" is last, as the facets answer lists it.
    Assert.Equal(["Contract", "No type"], filters.DocumentTypeOptions.Select(o => o.Label));
    Assert.Equal(["Finance", "Legal"], filters.TagOptions.Select(o => o.Label));
    Assert.Equal("teal", filters.TagOptions[0].Swatch?.Name);
    Assert.True(filters.HasTags);
    Assert.True(filters.HasDocumentTypes);
  }

  [Fact]
  public void ApplyFacets_NoTagOnTheDocumentsFound_SaysSoInsteadOfABlankList()
  {
    SearchFiltersViewModel filters = Filters();
    Assert.False(filters.HasNoFoundTags);
    SearchFacets facets = new([], [], [], [], null, new FacetHistogram("day", "UTC", []), 1);

    filters.ApplyFacets(facets);
    Assert.Empty(filters.TagOptions);
    Assert.True(filters.HasNoFoundTags);

    filters.ApplyFacets(facets with { Tags = [new FacetTag(Legal.Id, 2)] });
    Assert.False(filters.HasNoFoundTags);
  }

  [Fact]
  public void ShowArchived_On_AddsArchivedEntriesMarked_Off_HidesThemAgain()
  {
    SearchFiltersViewModel filters = Filters();

    filters.ShowArchived = true;

    Assert.Equal(["Contract", "Memo (archived)", "No type"], filters.DocumentTypeOptions.Select(o => o.Label));
    Assert.Equal(["Finance", "Legal", "Old (archived)"], filters.TagOptions.Select(o => o.Label));

    filters.ShowArchived = false;

    Assert.Equal(["Finance", "Legal"], filters.TagOptions.Select(o => o.Label));
  }

  [Fact]
  public void ShowArchived_OffWithAnArchivedTagSelected_KeepsThatTagShown()
  {
    SearchFiltersViewModel filters = Filters();
    filters.ShowArchived = true;
    filters.TagOptions.Single(o => o.Name == "Old").IsSelected = true;

    filters.ShowArchived = false;

    Assert.Equal(["Finance", "Legal", "Old (archived)"], filters.TagOptions.Select(o => o.Label));
  }

  [Fact]
  public void SetLists_Empty_HasNoTagsAndNoTypesButKeepsNoType()
  {
    SearchFiltersViewModel filters = new();

    Assert.False(filters.HasTags);
    Assert.False(filters.HasDocumentTypes);
    Assert.Equal(["No type"], filters.DocumentTypeOptions.Select(o => o.Label));
    Assert.Empty(filters.TagOptions);
  }

  [Fact]
  public void TryBuild_TypesNoTypeAndTags_MapToIdsAndIncludeUntyped()
  {
    SearchFiltersViewModel filters = Filters();
    filters.DocumentTypeOptions[0].IsSelected = true;
    filters.DocumentTypeOptions[1].IsSelected = true;
    filters.TagOptions[1].IsSelected = true;

    Assert.True(filters.TryBuild(Today, out SearchFilters built, out string? error), error);

    Assert.Equal([Contract.Id], built.DocumentTypeIds);
    Assert.True(built.IncludeUntyped);
    Assert.Equal([Legal.Id], built.TagIds);
    Assert.Equal(2, filters.ActiveCount);
    Assert.Equal("Filters (2)", filters.Label);
  }

  [Fact]
  public void Selecting_ATagOrType_RaisesAppliesAtOnce()
  {
    SearchFiltersViewModel filters = Filters();
    int raised = 0;
    filters.AppliesAtOnceChanged += (_, _) => raised++;

    filters.TagOptions[0].IsSelected = true;
    filters.DocumentTypeOptions[1].IsSelected = true;

    Assert.Equal(2, raised);
  }

  [Fact]
  public void SetLists_Again_KeepsTheSelectionWithoutRaisingAppliesAtOnce()
  {
    SearchFiltersViewModel filters = Filters();
    filters.TagOptions[0].IsSelected = true;
    int raised = 0;
    filters.AppliesAtOnceChanged += (_, _) => raised++;

    filters.SetLists([Contract], [Finance with { Name = "Finance team" }, Legal]);

    Assert.Equal(["Finance team"], filters.SelectedTags.Select(o => o.Name));
    Assert.Equal(0, raised);
  }

  [Fact]
  public void SetLists_SelectedTagDeleted_KeepsItSelectedUnderItsOldName()
  {
    SearchFiltersViewModel filters = Filters();
    filters.TagOptions[0].IsSelected = true;

    filters.SetLists([Contract], [Legal]);

    Assert.Equal(["Finance"], filters.SelectedTags.Select(o => o.Name));
    Assert.Contains(filters.TagOptions, o => o.Name == "Finance");
  }

  [Fact]
  public void Remove_DocumentTypeAndTag_UnselectsEach()
  {
    SearchFiltersViewModel filters = Filters();
    filters.DocumentTypeOptions[1].IsSelected = true;
    filters.TagOptions[0].IsSelected = true;

    filters.Remove(SearchFilterKind.DocumentType);
    Assert.Empty(filters.SelectedDocumentTypes);
    Assert.Single(filters.SelectedTags);

    filters.Remove(SearchFilterKind.Tag);
    Assert.Empty(filters.SelectedTags);
    Assert.Equal(0, filters.ActiveCount);
  }

  [Fact]
  public void AddTagFilter_KnownTag_SelectsItAndRaisesAppliesAtOnce()
  {
    SearchFiltersViewModel filters = Filters();
    bool raised = false;
    filters.AppliesAtOnceChanged += (_, _) => raised = true;

    filters.AddTagFilter(Legal.Id, "ignored", "red");

    Assert.Equal(["Legal"], filters.SelectedTags.Select(o => o.Name));
    Assert.Equal("purple", filters.SelectedTags[0].Swatch?.Name);
    Assert.True(raised);
  }

  [Fact]
  public void AddTagFilter_TagTheListsDontHold_AddsAnOptionWithTheGivenNameAndColour()
  {
    SearchFiltersViewModel filters = Filters();
    Guid unknown = Guid.NewGuid();

    filters.AddTagFilter(unknown, "New tag", "amber");

    MetadataFilterOption option = Assert.Single(filters.SelectedTags);
    Assert.Equal((unknown, "New tag", "amber"), (option.Id, option.Name, option.Swatch?.Name));
    Assert.Contains(option, filters.TagOptions);
  }

  [Fact]
  public void AddTagFilter_NullName_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new SearchFiltersViewModel().AddTagFilter(Guid.NewGuid(), null!, null)); // null! tests the guard.
  }

  [Fact]
  public void Chips_TypesAndTags_NamedAfterTheFileFilters()
  {
    SearchFiltersViewModel filters = Filters();
    filters.FileName = "lease";
    filters.DocumentTypeOptions[0].IsSelected = true;
    filters.DocumentTypeOptions[1].IsSelected = true;
    filters.TagOptions[0].IsSelected = true;
    filters.TagOptions[1].IsSelected = true;

    IReadOnlyList<SearchFilterChip> chips = SearchFilterChips.For(filters);

    Assert.Equal(
      [
        (SearchFilterKind.FileName, "File name: lease"),
        (SearchFilterKind.DocumentType, "Type: Contract, No type"),
        (SearchFilterKind.Tag, "All tags: Finance, Legal"),
      ],
      chips.Select(c => (c.Kind, c.Text)));
  }

  private static SearchFiltersViewModel Filters()
  {
    SearchFiltersViewModel filters = new();
    filters.SetLists([Contract, Memo], [Finance, Legal, Old]);
    return filters;
  }
}