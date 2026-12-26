using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class SearchFilterChipsTests
{
  [Fact]
  public void For_NothingSet_ReturnsNoChips()
  {
    Assert.Empty(SearchFilterChips.For(new SearchFiltersViewModel()));
  }

  [Fact]
  public void For_EveryFilterSet_ReturnsOneChipEachInPanelOrder()
  {
    SearchFiltersViewModel filters = new()
    {
      FileName = " lease ",
      DocumentNumbers = "10423,  10424",
      CreatedFrom = new DateTime(2020, 1, 1),
    };
    filters.AddAuthorFilter("Alex Morgan");
    filters.FileTypes[0].IsSelected = true;
    filters.FileTypes[5].IsSelected = true;
    filters.SelectUploadedPreset(UploadedPreset.Last30Days);

    IReadOnlyList<SearchFilterChip> chips = SearchFilterChips.For(filters);

    Assert.Equal(
      [
        (SearchFilterKind.FileType, "File: PDF, DOCX"),
        (SearchFilterKind.Uploaded, "Uploaded: last 30 days"),
        (SearchFilterKind.Created, "Created: from 1 Jan 2020"),
        (SearchFilterKind.DocumentNumber, "Document: 10423, 10424"),
        (SearchFilterKind.Author, "Author: Alex Morgan"),
        (SearchFilterKind.FileName, "File name: lease"),
      ],
      chips.Select(c => (c.Kind, c.Text)));
  }

  // UI-46: a whole group goes by its own name, a part of one by its types.
  [Fact]
  public void For_WholeGroupAndPartOfAnother_NamesTheGroupAndTheType()
  {
    SearchFiltersViewModel filters = new();
    filters.FileTypeGroups.Single(g => g.Label == "Excel").ToggleCommand.Execute(null);
    filters.FileTypes.Single(t => t.Label == "DOCX").IsSelected = true;

    Assert.Equal("File: DOCX, Excel", Assert.Single(SearchFilterChips.For(filters)).Text);
  }

  [Fact]
  public void For_UploadedByMe_SaysMe()
  {
    SearchFiltersViewModel filters = new();
    filters.ApplyFacets(UploaderFacets());

    filters.UploaderOptions.Single(o => o.IsMe).IsSelected = true;

    SearchFilterChip chip = Assert.Single(SearchFilterChips.For(filters));
    Assert.Equal((SearchFilterKind.UploadedBy, "Uploaded by: Me"), (chip.Kind, chip.Text));
  }

  [Fact]
  public void For_UploadedByTwoPeople_NamesThem()
  {
    SearchFiltersViewModel filters = new();
    filters.ApplyFacets(UploaderFacets());

    foreach (UploaderFilterOption option in filters.UploaderOptions.Where(o => !o.IsMe))
    {
      option.IsSelected = true;
    }

    Assert.Equal("Uploaded by: Jordan Lee, Sam Patel", Assert.Single(SearchFilterChips.For(filters)).Text);
  }

  [Fact]
  public void For_UploadedRange_DescribesTheDays()
  {
    SearchFiltersViewModel filters = new() { UploadedFrom = new DateTime(2026, 12, 1), UploadedTo = new DateTime(2026, 12, 18) };

    Assert.Equal("Uploaded: 1 Dec 2026 – 18 Dec 2026", Assert.Single(SearchFilterChips.For(filters)).Text);
  }

  // POC-6: an answer naming the caller and two uploaders, so the Uploaded by options exist.
  private static SearchFacets UploaderFacets() => new(
    [],
    [],
    [],
    [new FacetUploader("p-me", "Robin Diaz", true, 3), new FacetUploader("p-2", "Jordan Lee", false, 8), new FacetUploader("p-3", "Sam Patel", false, 2)],
    null,
    new FacetHistogram("day", "UTC", []),
    1);

  [Theory]
  [InlineData(UploadedPreset.None, null)]
  [InlineData(UploadedPreset.Today, "today")]
  [InlineData(UploadedPreset.Last7Days, "last 7 days")]
  [InlineData(UploadedPreset.Last30Days, "last 30 days")]
  [InlineData(UploadedPreset.ThisYear, "this year")]
  public void DescribePreset_Preset_ReturnsItsWords(UploadedPreset preset, string? expected)
  {
    Assert.Equal(expected, SearchFilterChips.DescribePreset(preset));
  }

  [Fact]
  public void DescribeRange_OnlyOneSide_SaysFromOrUntil()
  {
    Assert.Equal("from 1 Dec 2026", SearchFilterChips.DescribeRange(new DateTime(2026, 12, 1), null));
    Assert.Equal("until 18 Dec 2026", SearchFilterChips.DescribeRange(null, new DateTime(2026, 12, 18)));
    Assert.Null(SearchFilterChips.DescribeRange(null, null));
  }

  [Fact]
  public void RemoveName_Chip_NamesTheFilter()
  {
    Assert.Equal("Remove filter File: PDF", new SearchFilterChip(SearchFilterKind.FileType, "File: PDF").RemoveName);
  }

  [Fact]
  public void For_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SearchFilterChips.For(null!)); // null! tests the guard.
  }
}