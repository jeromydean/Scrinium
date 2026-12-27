using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// UI-46: the quick filter row and the values that filter when clicked, over the search's one set of filters.
public sealed class QuickFiltersViewModelTests
{
  private static readonly DocumentTypeSummary Invoice = new(Guid.NewGuid(), "Invoice", null, false);
  private static readonly TagSummary Finance = new(Guid.NewGuid(), "Finance", "teal", null, false);
  private static readonly TagSummary Legal = new(Guid.NewGuid(), "Legal", "teal", null, false);

  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero));
  private readonly Mock<IScriniumApiClient> _api = new();

  public QuickFiltersViewModelTests()
  {
    _api.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(1, 0, 50, [new SearchHit(Guid.NewGuid(), Guid.NewGuid(), 1, 7)]));
  }

  private SearchViewModel Create()
  {
    SearchViewModel search = new(_api.Object, _time, new MetadataLists(_api.Object, _time), TestPreferences.Service());
    search.Filters.SetLists([Invoice], [Finance, Legal]);
    return search;
  }

  private void VerifySearches(int count) =>
    _api.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Exactly(count));

  [Fact]
  public void Buttons_NothingSet_ShowTheirNames()
  {
    QuickFiltersViewModel quick = Create().QuickFilters;

    Assert.Equal(["Type", "Tags", "Date", "Uploaded by"], quick.Buttons.Select(b => b.Text));
    Assert.All(quick.Buttons, b => Assert.False(b.HasSelection));
    Assert.Equal("Type filter", quick.Type.AccessibleName);
  }

  [Fact]
  public void Buttons_FiltersSet_SayWhatIsSelected()
  {
    SearchViewModel search = Create();
    search.Filters.DocumentTypeOptions[0].IsSelected = true;
    search.Filters.TagOptions[0].IsSelected = true;
    search.Filters.TagOptions[1].IsSelected = true;
    search.Filters.SelectUploadedPreset(UploadedPreset.Last30Days);
    search.Filters.AddUploaderFilter("p-1", "Dana Smith", isMe: false);

    Assert.Equal(["Type: Invoice", "Tags: 2", "Uploaded: 30 days", "Uploaded by: Dana Smith"], search.QuickFilters.Buttons.Select(b => b.Text));
    Assert.Equal("Tags filter, 2", search.QuickFilters.Tags.AccessibleName);
    Assert.Equal("Clear the Tags filter", search.QuickFilters.Tags.ClearName);
  }

  // WORK-1
  [Fact]
  public void Buttons_StatusAndAssigneeUsed_ShowAfterType()
  {
    SearchViewModel search = Create();

    search.Filters.Used = new UsedFilters(true, true, false, true, false);

    Assert.Equal(["Type", "Status", "Assigned to", "Tags", "Date", "Uploaded by"], search.QuickFilters.Buttons.Select(b => b.Text));
    Assert.Equal(["Uploaded", "Due"], search.QuickFilters.Dates.Select(d => d.Name));
    Assert.True(search.QuickFilters.HasDates);
  }

  [Fact]
  public void Dates_NothingUsed_OffersOnlyUploaded()
  {
    QuickFiltersViewModel quick = Create().QuickFilters;

    Assert.False(quick.HasDates);
    Assert.True(quick.IsUploadedDate);
    Assert.Null(quick.SelectedDay);
  }

  [Fact]
  public void DateText_OneAndTwoDates_NamesTheDateThenHowMany()
  {
    SearchViewModel search = Create();
    search.Filters.Used = new UsedFilters(false, false, true, true, true);

    search.Filters.Due.Choices[0].IsSelected = true;
    Assert.Equal("Due: Overdue", search.QuickFilters.Date.Text);

    search.Filters.SelectUploadedPreset(UploadedPreset.Last7Days);
    Assert.Equal("Date: 2", search.QuickFilters.Date.Text);
    Assert.DoesNotContain(search.FilterChips, c => c.Kind is SearchFilterKind.Due or SearchFilterKind.Uploaded);
  }

  [Fact]
  public void DateOpened_DueInUse_OpensOnDue()
  {
    SearchViewModel search = Create();
    search.Filters.Used = new UsedFilters(false, false, true, true, true);
    search.Filters.Due.Choices[1].IsSelected = true;

    search.QuickFilters.Date.Panel.Toggle();

    Assert.Equal(SearchFilterKind.Due, search.QuickFilters.SelectedDate);
    Assert.Same(search.Filters.Due, search.QuickFilters.SelectedDay);
    Assert.True(search.QuickFilters.Dates.Single(d => d.Name == "Due").IsSelected);

    search.QuickFilters.SelectDateCommand.Execute(search.QuickFilters.Dates.Single(d => d.Name == "Expires"));
    Assert.Same(search.Filters.Expires, search.QuickFilters.SelectedDay);
  }

  [Fact]
  public async Task ClearQuickFilterCommand_Date_EmptiesAllFourDatesWithOneSearch()
  {
    SearchViewModel search = Create();
    search.Filters.Used = new UsedFilters(false, false, true, true, true);
    search.Filters.Due.Choices[0].IsSelected = true;
    search.Filters.Expires.Choices[0].IsSelected = true;
    search.Filters.DocumentDate.Choices[0].IsSelected = true;
    search.Filters.SelectUploadedPreset(UploadedPreset.Last7Days);
    await search.SearchCommand.ExecuteAsync(null);

    await search.ClearQuickFilterCommand.ExecuteAsync(search.QuickFilters.Date);
    _time.Advance(SearchViewModel.FilterDebounce);
    await search.PendingFilterApply;

    Assert.False(search.Filters.HasActiveFilters);
    Assert.Equal("Date", search.QuickFilters.Date.Text);
    VerifySearches(2);
  }

  [Fact]
  public void SetShownCount_StatusShownTagsNot_TagsGetAChip()
  {
    SearchViewModel search = Create();
    search.Filters.Used = new UsedFilters(true, true, false, false, false);
    search.Filters.AssignedTo.Unassigned.IsSelected = true;
    search.Filters.TagOptions[0].IsSelected = true;

    search.QuickFilters.SetShownCount(3);

    Assert.True(search.QuickFilters.AssignedTo.IsShown);
    Assert.False(search.QuickFilters.Tags.IsShown);
    Assert.Equal(["Tag: Finance"], search.FilterChips.Select(c => c.Text));
  }

  [Fact]
  public async Task FilterByCommand_StatusAndAssignee_SearchWithThem()
  {
    SearchViewModel search = Create();
    await search.SearchCommand.ExecuteAsync(null);
    Guid status = Guid.NewGuid();
    Guid dana = Guid.NewGuid();

    await search.FilterByCommand.ExecuteAsync(FilterLink.ForStatus(status, "Approved", StatusCategories.Done));
    await search.FilterByCommand.ExecuteAsync(FilterLink.ForAssignee(dana, "Dana Smith"));

    Assert.Equal(["Type", "Status: Approved", "Assigned to: Dana Smith", "Tags", "Date", "Uploaded by"], search.QuickFilters.Buttons.Select(b => b.Text));
    _api.Verify(
      c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.StatusIds.SequenceEqual(new[] { status }) && f.AssignedTo.SequenceEqual(new[] { dana.ToString() })), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()),
      Times.Once);
  }

  [Fact]
  public async Task RefreshUsedFilters_AnswerThenForget_ShowsAndHidesTheFilters()
  {
    SearchViewModel search = Create();
    _api.Setup(c => c.GetUsedFiltersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new UsedFilters(true, false, false, true, false));

    search.RefreshUsedFilters();
    await search.PendingUsedFilters;

    Assert.True(search.Filters.IsStatusVisible);
    Assert.False(search.Filters.IsAssignedToVisible);
    Assert.Contains(search.SortOptions, o => o.Field == SearchSortField.Due);
    Assert.DoesNotContain(search.SortOptions, o => o.Field == SearchSortField.DocumentDate);

    search.ForgetUsedFilters();
    Assert.False(search.Filters.IsStatusVisible);
  }

  [Fact]
  public async Task RefreshUsedFilters_Fails_LeavesTheFiltersHidden()
  {
    SearchViewModel search = Create();
    _api.Setup(c => c.GetUsedFiltersAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("Down."));

    search.RefreshUsedFilters();
    await search.PendingUsedFilters;

    Assert.False(search.Filters.IsStatusVisible || search.Filters.IsAssignedToVisible || search.Filters.IsDueVisible || search.Filters.IsDocumentDateVisible);
    Assert.False(search.HasSearchError);
  }

  [Fact]
  public void FilterChips_ButtonShown_LeavesItsFilterOut()
  {
    SearchViewModel search = Create();
    search.Filters.DocumentTypeOptions[0].IsSelected = true;
    search.Filters.AddUploaderFilter("p-1", "Dana Smith", isMe: false);
    search.Filters.FileName = "lease";

    Assert.Equal(["File name: lease"], search.FilterChips.Select(c => c.Text));

    // The last button no longer fits: its filter needs a chip.
    search.QuickFilters.SetShownCount(3);
    Assert.Equal(["File name: lease", "Uploaded by: Dana Smith"], search.FilterChips.Select(c => c.Text));
    Assert.False(search.QuickFilters.UploadedBy.IsShown);

    search.QuickFilters.SetShownCount(4);
    Assert.Equal(["File name: lease"], search.FilterChips.Select(c => c.Text));
  }

  [Fact]
  public void Open_AnotherList_ClosesTheFirstAndTheOverlay()
  {
    SearchViewModel search = Create();
    search.Filters.Panel.IsOpen = true;

    search.QuickFilters.Type.Panel.Toggle();
    Assert.False(search.Filters.Panel.IsOpen);

    search.QuickFilters.Tags.Panel.Toggle();
    Assert.False(search.QuickFilters.Type.Panel.IsOpen);

    search.Filters.Panel.Toggle();
    Assert.False(search.QuickFilters.Tags.Panel.IsOpen);
    Assert.True(search.Filters.Panel.IsOpen);
    Assert.True(search.DismissFilters());
    Assert.False(search.DismissFilters());
  }

  [Fact]
  public void SetShownCount_OpenButtonGoes_ClosesItsList()
  {
    QuickFiltersViewModel quick = Create().QuickFilters;
    quick.UploadedBy.Panel.Toggle();

    quick.SetShownCount(2);

    Assert.False(quick.UploadedBy.Panel.IsOpen);
  }

  [Fact]
  public async Task ClearQuickFilterCommand_AfterASearch_EmptiesThatFilterAndSearchesOnce()
  {
    SearchViewModel search = Create();
    search.Filters.TagOptions[0].IsSelected = true;
    search.Filters.TagOptions[1].IsSelected = true;
    search.Filters.FileName = "lease";
    await search.SearchCommand.ExecuteAsync(null);

    await search.ClearQuickFilterCommand.ExecuteAsync(search.QuickFilters.Tags);
    _time.Advance(SearchViewModel.FilterDebounce);
    await search.PendingFilterApply;

    Assert.False(search.QuickFilters.Tags.HasSelection);
    Assert.Equal(1, search.Filters.ActiveCount);
    VerifySearches(2);
  }

  [Fact]
  public async Task FilterByCommand_EachKind_AddsToTheFiltersWithOneSearchPerClick()
  {
    SearchViewModel search = Create();
    await search.SearchCommand.ExecuteAsync(null);

    await search.FilterByCommand.ExecuteAsync(FilterLink.ForDocumentType(Invoice.Id, Invoice.Name));
    await search.FilterByCommand.ExecuteAsync(FilterLink.ForAuthor("Jo Lee "));
    await search.FilterByCommand.ExecuteAsync(new FilterLink(SearchFilterKind.UploadedBy, "Dana Smith", "p-1"));
    _time.Advance(SearchViewModel.FilterDebounce);
    await search.PendingFilterApply;

    VerifySearches(4);
    _api.Verify(
      c => c.SearchAsync(
        It.IsAny<string>(),
        It.Is<SearchFilters>(f => f.DocumentTypeIds.Contains(Invoice.Id) && f.AuthorNames.Contains("Jo Lee ") && f.UploadedBy.Contains("p-1")),
        It.IsAny<SearchSort>(),
        0,
        SearchViewModel.PageSize,
        It.IsAny<CancellationToken>()),
      Times.Once);
  }

  [Fact]
  public async Task ShowFilteredByAsync_BeforeAnySearch_Searches()
  {
    SearchViewModel search = Create();

    await search.ShowFilteredByAsync(new FilterLink(SearchFilterKind.Author, "Jo Lee", "Jo Lee"));

    Assert.Equal(["Author: Jo Lee"], search.FilterChips.Select(c => c.Text));
    VerifySearches(1);
  }

  [Fact]
  public void SearchResultItem_TypeAndAuthor_AreTheClickablePartsOfTheFactsLine()
  {
    SearchHit hit = new(Guid.NewGuid(), Guid.NewGuid(), 1, 7, FileAuthor: " Jo Lee ", DocumentType: new HitDocumentType(Invoice.Id, Invoice.Name));

    SearchResultItem item = SearchResultItem.From(hit, TimeZoneInfo.Utc);

    Assert.Equal(item.Detail, DetailPart.TextOf(item.DetailParts));
    Assert.Equal([item.TypeLink, item.AuthorLink], item.DetailParts.Where(p => p.Link is not null).Select(p => p.Link));
    Assert.Equal(("Jo Lee", " Jo Lee ", "Show documents by Jo Lee"), (item.AuthorLink?.Text, item.AuthorLink?.Value, item.AuthorLink?.ToolTip));

    item.ApplyProperties(null, []);
    Assert.Null(item.TypeLink);
    Assert.Equal([item.AuthorLink], item.DetailParts.Where(p => p.Link is not null).Select(p => p.Link));
  }
}