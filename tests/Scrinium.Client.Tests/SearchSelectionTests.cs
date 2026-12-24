using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// UI-26 (POC-5): the result check boxes and the selection bar's count.
public sealed class SearchSelectionTests
{
  private readonly FakeTimeProvider _time = new();
  private readonly Mock<IScriniumApiClient> _api = new();

  [Fact]
  public async Task ToggleSelection_OneRow_TicksItAndCountsIt()
  {
    SearchViewModel search = await SearchWithAsync(3);

    search.ToggleSelection(search.Results[1], extendRange: false);

    Assert.True(search.Results[1].IsSelected);
    Assert.Equal(1, search.SelectionCount);
    Assert.True(search.HasSelection);
    Assert.Equal("1 selected", search.SelectionText);
    Assert.Equal([search.Results[1]], search.SelectedItems);
  }

  [Fact]
  public async Task ToggleSelection_TickedRowAgain_UnticksIt()
  {
    SearchViewModel search = await SearchWithAsync(3);
    search.ToggleSelection(search.Results[1], extendRange: false);

    search.ToggleSelection(search.Results[1], extendRange: false);

    Assert.False(search.Results[1].IsSelected);
    Assert.False(search.HasSelection);
  }

  [Fact]
  public async Task ToggleSelection_ShiftAfterATick_TicksTheRangeBetween()
  {
    SearchViewModel search = await SearchWithAsync(6);
    search.ToggleSelection(search.Results[1], extendRange: false);

    search.ToggleSelection(search.Results[4], extendRange: true);

    Assert.Equal([false, true, true, true, true, false], search.Results.Select(r => r.IsSelected));
    Assert.Equal("4 selected", search.SelectionText);
  }

  [Fact]
  public async Task ToggleSelection_ShiftWithoutAnEarlierClick_TicksOnlyThatRow()
  {
    SearchViewModel search = await SearchWithAsync(4);

    search.ToggleSelection(search.Results[2], extendRange: true);

    Assert.Equal([false, false, true, false], search.Results.Select(r => r.IsSelected));
  }

  [Fact]
  public async Task ToggleSelection_PastTheLimit_IsRefusedWithTheNote()
  {
    SearchViewModel search = await SearchWithAsync(SearchViewModel.MaxSelection + 1);
    search.ToggleSelection(search.Results[0], extendRange: false);
    search.ToggleSelection(search.Results[SearchViewModel.MaxSelection - 1], extendRange: true);
    Assert.Equal(SearchViewModel.MaxSelection, search.SelectionCount);

    search.ToggleSelection(search.Results[SearchViewModel.MaxSelection], extendRange: false);

    Assert.False(search.Results[SearchViewModel.MaxSelection].IsSelected);
    Assert.Equal(SearchViewModel.MaxSelection, search.SelectionCount);
    Assert.Equal(SearchViewModel.SelectionLimitMessage, search.SelectionNote);
  }

  [Fact]
  public async Task ClearSelectionCommand_SomeTicked_UnticksAll()
  {
    SearchViewModel search = await SearchWithAsync(3);
    search.ToggleSelection(search.Results[0], extendRange: false);
    search.ToggleSelection(search.Results[2], extendRange: false);

    search.ClearSelectionCommand.Execute(null);

    Assert.All(search.Results, r => Assert.False(r.IsSelected));
    Assert.Equal(0, search.SelectionCount);
  }

  [Fact]
  public async Task SearchCommand_NewQuery_ClearsTheSelection()
  {
    SearchViewModel search = await SearchWithAsync(3);
    search.ToggleSelection(search.Results[0], extendRange: false);

    search.Query = "other";
    await search.SearchCommand.ExecuteAsync(null);

    Assert.False(search.HasSelection);
    Assert.All(search.Results, r => Assert.False(r.IsSelected));
  }

  [Fact]
  public async Task SearchCommand_NewSort_ClearsTheSelection()
  {
    SearchViewModel search = await SearchWithAsync(3);
    search.ToggleSelection(search.Results[0], extendRange: false);

    search.SelectedSortField = SearchSortField.Uploaded;
    await search.SearchCommand.ExecuteAsync(null);

    Assert.False(search.HasSelection);
  }

  [Fact]
  public async Task Clear_SignOut_ClearsTheSelection()
  {
    SearchViewModel search = await SearchWithAsync(3);
    search.ToggleSelection(search.Results[0], extendRange: false);

    search.Clear();

    Assert.False(search.HasSelection);
  }

  [Fact]
  public async Task ToggleResultSelectionCommand_Row_TicksIt()
  {
    SearchViewModel search = await SearchWithAsync(2);

    search.ToggleResultSelectionCommand.Execute(search.Results[0]);

    Assert.True(search.Results[0].IsSelected);
  }

  private async Task<SearchViewModel> SearchWithAsync(int count)
  {
    List<SearchHit> hits = Enumerable.Range(1, count).Select(i => new SearchHit(Guid.NewGuid(), Guid.NewGuid(), 1, i, Title: "Document " + i)).ToList();
    _api.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(count, 0, count, hits));
    SearchViewModel search = new(_api.Object, _time, new MetadataLists(_api.Object, _time), TestPreferences.Service()) { Query = "invoice" };
    await search.SearchCommand.ExecuteAsync(null);
    return search;
  }
}