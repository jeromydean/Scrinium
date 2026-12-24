using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class SearchFiltersViewModelTests
{
  [Fact]
  public void TryBuild_NothingSet_ReturnsNone()
  {
    SearchFiltersViewModel filters = new();

    bool valid = filters.TryBuild(new DateOnly(2026, 12, 22), out SearchFilters built, out string? error);

    Assert.True(valid);
    Assert.Null(error);
    Assert.Same(SearchFilters.None, built);
    Assert.Equal(0, filters.ActiveCount);
    Assert.Equal("Filters", filters.Label);
  }

  [Fact]
  public void TryBuild_EveryControlSet_MapsToItsFilter()
  {
    SearchFiltersViewModel filters = new()
    {
      FileName = "  invoice march ",
      Author = " doe ",
      DocumentNumbers = "10423, 10424 7",
      UploadedFrom = new DateTime(2026, 12, 1, 15, 0, 0),
      UploadedTo = new DateTime(2026, 12, 3),
      CreatedFrom = new DateTime(2020, 1, 1),
      CreatedTo = new DateTime(2020, 12, 31),
    };
    Option(filters, "PDF").IsSelected = true;
    Option(filters, "TIFF").IsSelected = true;

    bool valid = filters.TryBuild(new DateOnly(2026, 12, 22), out SearchFilters built, out string? error);

    Assert.True(valid);
    Assert.Null(error);
    Assert.Equal("invoice march", built.FileName);
    Assert.Equal("doe", built.Author);
    Assert.Equal([10423L, 10424L, 7L], built.DocumentNumbers);
    Assert.Equal(["application/pdf", "image/tiff"], built.ContentTypes);
    Assert.Equal(new DateOnly(2026, 12, 1), built.UploadedFrom);
    Assert.Equal(new DateOnly(2026, 12, 3), built.UploadedTo);
    Assert.Equal(new DateOnly(2020, 1, 1), built.CreatedFrom);
    Assert.Equal(new DateOnly(2020, 12, 31), built.CreatedTo);
    Assert.Empty(built.UploadedBy);
    Assert.Empty(built.FileMeta);
  }

  [Theory]
  [InlineData(" ")]
  [InlineData("")]
  [InlineData(null)]
  public void TryBuild_BlankText_IsNotSet(string? text)
  {
    SearchFiltersViewModel filters = new() { FileName = text, Author = text, DocumentNumbers = text, UploadedTo = new DateTime(2026, 1, 1) };

    filters.TryBuild(new DateOnly(2026, 12, 22), out SearchFilters built, out _);

    Assert.Null(built.FileName);
    Assert.Null(built.Author);
    Assert.Empty(built.DocumentNumbers);
    Assert.Equal(1, filters.ActiveCount);
  }

  [Theory]
  [InlineData("12a")]
  [InlineData("0")]
  [InlineData("-5")]
  [InlineData("1.5")]
  [InlineData("99999999999999999999")]
  public void TryBuild_BadDocumentNumber_ReturnsTheError(string text)
  {
    SearchFiltersViewModel filters = new() { DocumentNumbers = "10, " + text };

    bool valid = filters.TryBuild(new DateOnly(2026, 12, 22), out SearchFilters built, out string? error);

    Assert.False(valid);
    Assert.Equal(SearchFiltersViewModel.DocumentNumberError, error);
    Assert.Same(SearchFilters.None, built);
  }

  [Fact]
  public void TryBuild_TwentyDocumentNumbers_IsValid()
  {
    SearchFiltersViewModel filters = new() { DocumentNumbers = string.Join(",", Enumerable.Range(1, 20)) };

    Assert.True(filters.TryBuild(new DateOnly(2026, 12, 22), out SearchFilters built, out _));
    Assert.Equal(20, built.DocumentNumbers.Count);
  }

  [Fact]
  public void TryBuild_TwentyOneDocumentNumbers_ReturnsTheError()
  {
    SearchFiltersViewModel filters = new() { DocumentNumbers = string.Join(" ", Enumerable.Range(1, 21)) };

    Assert.False(filters.TryBuild(new DateOnly(2026, 12, 22), out _, out string? error));
    Assert.Equal(SearchFiltersViewModel.TooManyDocumentNumbersError, error);
  }

  [Fact]
  public void TryBuild_UploadFromAfterTo_ReturnsTheError()
  {
    SearchFiltersViewModel filters = new() { UploadedFrom = new DateTime(2026, 12, 2), UploadedTo = new DateTime(2026, 12, 1) };

    Assert.False(filters.TryBuild(new DateOnly(2026, 12, 22), out _, out string? error));
    Assert.Equal(SearchFiltersViewModel.UploadedRangeError, error);
  }

  [Fact]
  public void TryBuild_CreatedFromAfterTo_ReturnsTheError()
  {
    SearchFiltersViewModel filters = new() { CreatedFrom = new DateTime(2026, 12, 2), CreatedTo = new DateTime(2026, 12, 1) };

    Assert.False(filters.TryBuild(new DateOnly(2026, 12, 22), out _, out string? error));
    Assert.Equal(SearchFiltersViewModel.CreatedRangeError, error);
  }

  [Fact]
  public void TryBuild_SameDayOnBothSides_IsValid()
  {
    SearchFiltersViewModel filters = new()
    {
      UploadedFrom = new DateTime(2026, 12, 1, 18, 0, 0),
      UploadedTo = new DateTime(2026, 12, 1, 9, 0, 0),
      CreatedFrom = new DateTime(2026, 12, 1),
      CreatedTo = new DateTime(2026, 12, 1),
    };

    Assert.True(filters.TryBuild(new DateOnly(2026, 12, 22), out SearchFilters built, out _));
    Assert.Equal(built.UploadedFrom, built.UploadedTo);
  }

  [Fact]
  public void ActiveCount_DatePairsAndFileTypes_CountOnceEach()
  {
    SearchFiltersViewModel filters = new()
    {
      FileName = "invoice",
      UploadedFrom = new DateTime(2026, 1, 1),
      UploadedTo = new DateTime(2026, 2, 1),
      CreatedTo = new DateTime(2020, 1, 1),
    };
    Option(filters, "PDF").IsSelected = true;
    Option(filters, "PNG").IsSelected = true;

    Assert.Equal(4, filters.ActiveCount);
    Assert.Equal("Filters (4)", filters.Label);
  }

  [Fact]
  public void FileTypeTicked_Always_RaisesActiveCountAndLabelChanged()
  {
    SearchFiltersViewModel filters = new();
    List<string?> changed = [];
    filters.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    Option(filters, "JPEG").IsSelected = true;

    Assert.Contains(nameof(SearchFiltersViewModel.ActiveCount), changed);
    Assert.Contains(nameof(SearchFiltersViewModel.Label), changed);
    Assert.Equal("Filters (1)", filters.Label);
  }

  [Fact]
  public void FileTypes_Always_FollowSearchFileTypes()
  {
    SearchFiltersViewModel filters = new();

    Assert.Equal(SearchFileTypes.All, filters.FileTypes.Select(o => o.FileType));
    Assert.All(filters.FileTypes, o => Assert.False(o.IsSelected));
  }

  [Fact]
  public void Clear_EverythingSet_ResetsToNone()
  {
    SearchFiltersViewModel filters = new()
    {
      FileName = "a",
      Author = "b",
      DocumentNumbers = "1",
      UploadedFrom = new DateTime(2026, 1, 1),
      UploadedTo = new DateTime(2026, 1, 2),
      CreatedFrom = new DateTime(2020, 1, 1),
      CreatedTo = new DateTime(2020, 1, 2),
    };
    Option(filters, "PDF").IsSelected = true;

    filters.Clear();

    Assert.Equal(0, filters.ActiveCount);
    Assert.True(filters.TryBuild(new DateOnly(2026, 12, 22), out SearchFilters built, out _));
    Assert.Same(SearchFilters.None, built);
    Assert.All(filters.FileTypes, o => Assert.False(o.IsSelected));
  }

  private static SearchFileTypeOption Option(SearchFiltersViewModel filters, string label) =>
    filters.FileTypes.Single(o => o.Label == label);

  [Fact]
  public void HasActiveFilters_SetThenCleared_FollowsTheCount()
  {
    SearchFiltersViewModel filters = new();
    List<string?> changed = [];
    filters.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
    Assert.False(filters.HasActiveFilters);

    filters.FileName = "march";
    Assert.True(filters.HasActiveFilters);
    Assert.Contains(nameof(SearchFiltersViewModel.HasActiveFilters), changed);

    filters.Clear();
    Assert.False(filters.HasActiveFilters);
  }

  [Fact]
  public void HasActiveFilters_FileTypeTicked_IsTrueAndRaised()
  {
    SearchFiltersViewModel filters = new();
    List<string?> changed = [];
    filters.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    filters.FileTypes[0].IsSelected = true;

    Assert.True(filters.HasActiveFilters);
    Assert.Contains(nameof(SearchFiltersViewModel.HasActiveFilters), changed);
  }

  [Theory]
  [InlineData(UploadedPreset.None, null)]
  [InlineData(UploadedPreset.Today, "2026-12-22")]
  [InlineData(UploadedPreset.Last7Days, "2026-12-16")]
  [InlineData(UploadedPreset.Last30Days, "2026-11-23")]
  [InlineData(UploadedPreset.ThisYear, "2026-01-01")]
  public void PresetStart_Preset_ReturnsItsFirstDay(UploadedPreset preset, string? expected)
  {
    DateOnly? expectedDay = expected is null ? null : DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture);

    Assert.Equal(expectedDay, SearchFiltersViewModel.PresetStart(preset, new DateOnly(2026, 12, 22)));
  }

  [Fact]
  public void TryBuild_PresetSet_SendsTheRangeFromToday()
  {
    SearchFiltersViewModel filters = new();
    filters.SelectUploadedPreset(UploadedPreset.ThisYear);

    Assert.True(filters.TryBuild(new DateOnly(2026, 12, 22), out SearchFilters built, out _));

    Assert.Equal(new DateOnly(2026, 1, 1), built.UploadedFrom);
    Assert.Null(built.UploadedTo);
    Assert.Equal(1, filters.ActiveCount);
  }

  [Fact]
  public void SelectUploadedPreset_DatesEnteredBefore_EmptiesThem()
  {
    SearchFiltersViewModel filters = new() { UploadedFrom = new DateTime(2026, 1, 1), UploadedTo = new DateTime(2026, 2, 1) };

    filters.SelectUploadedPreset(UploadedPreset.Today);

    Assert.Null(filters.UploadedFrom);
    Assert.Null(filters.UploadedTo);
    Assert.True(filters.IsUploadedToday);
  }

  [Fact]
  public void UploadedFrom_EnteredWhilePresetSet_ClearsThePreset()
  {
    SearchFiltersViewModel filters = new();
    filters.SelectUploadedPreset(UploadedPreset.Last7Days);

    filters.UploadedFrom = new DateTime(2026, 1, 1);

    Assert.Equal(UploadedPreset.None, filters.UploadedPreset);
    Assert.False(filters.IsUploadedLast7Days);
  }

  [Fact]
  public void IsUploadedLast30Days_SetThenUnset_SelectsThenClearsThePreset()
  {
    SearchFiltersViewModel filters = new();

    filters.IsUploadedLast30Days = true;
    Assert.Equal(UploadedPreset.Last30Days, filters.UploadedPreset);

    filters.IsUploadedLast30Days = false;
    Assert.Equal(UploadedPreset.None, filters.UploadedPreset);
  }

  [Fact]
  public void IsUploadedToday_UnsetWhileAnotherPresetIsSet_KeepsTheOther()
  {
    SearchFiltersViewModel filters = new();
    filters.SelectUploadedPreset(UploadedPreset.ThisYear);

    filters.IsUploadedToday = false;

    Assert.Equal(UploadedPreset.ThisYear, filters.UploadedPreset);
  }

  [Fact]
  public void AppliesAtOnceChanged_FileTypePresetOrDate_IsRaisedButNotForText()
  {
    SearchFiltersViewModel filters = new();
    int raised = 0;
    filters.AppliesAtOnceChanged += (_, _) => raised++;

    filters.FileName = "march";
    filters.Author = "doe";
    filters.DocumentNumbers = "1";
    Assert.Equal(0, raised);

    filters.FileTypes[0].IsSelected = true;
    filters.SelectUploadedPreset(UploadedPreset.Today);
    filters.CreatedTo = new DateTime(2026, 1, 1);

    Assert.Equal(3, raised);
  }

  [Fact]
  public void HasPendingTextChanges_TextChangedThenMarkApplied_FollowsTheText()
  {
    SearchFiltersViewModel filters = new();
    Assert.False(filters.HasPendingTextChanges);

    filters.Author = "doe";
    Assert.True(filters.HasPendingTextChanges);

    filters.MarkApplied();
    Assert.False(filters.HasPendingTextChanges);
  }

  [Theory]
  [InlineData(SearchFilterKind.FileType)]
  [InlineData(SearchFilterKind.Uploaded)]
  [InlineData(SearchFilterKind.Created)]
  [InlineData(SearchFilterKind.DocumentNumber)]
  [InlineData(SearchFilterKind.Author)]
  [InlineData(SearchFilterKind.FileName)]
  public void Remove_OneKind_EmptiesOnlyThatFilter(SearchFilterKind kind)
  {
    SearchFiltersViewModel filters = new()
    {
      FileName = "lease",
      Author = "doe",
      DocumentNumbers = "1",
      CreatedFrom = new DateTime(2020, 1, 1),
    };
    filters.FileTypes[0].IsSelected = true;
    filters.SelectUploadedPreset(UploadedPreset.Today);

    filters.Remove(kind);

    Assert.Equal(5, filters.ActiveCount);
    Assert.DoesNotContain(SearchFilterChips.For(filters), c => c.Kind == kind);
  }

  [Fact]
  public void TryBuild_UploadersTicked_SendsTheirPrincipalIdsMeFirst()
  {
    SearchFiltersViewModel filters = new();
    filters.ApplyFacets(UploaderFacets());
    foreach (UploaderFilterOption option in filters.UploaderOptions)
    {
      option.IsSelected = true;
    }

    Assert.True(filters.TryBuild(new DateOnly(2026, 12, 23), out SearchFilters built, out _));

    Assert.Equal(["p-me", "p-2", "p-3"], built.UploadedBy);
    Assert.Equal(1, filters.ActiveCount);
  }

  [Fact]
  public void Remove_UploadedBy_UntickesEveryUploader()
  {
    SearchFiltersViewModel filters = new();
    filters.ApplyFacets(UploaderFacets());
    filters.UploaderOptions[0].IsSelected = true;
    filters.UploaderOptions[1].IsSelected = true;

    filters.Remove(SearchFilterKind.UploadedBy);

    Assert.All(filters.UploaderOptions, o => Assert.False(o.IsSelected));
    Assert.Equal(0, filters.ActiveCount);
  }

  [Fact]
  public void Clear_UploaderTicked_UntickesIt()
  {
    SearchFiltersViewModel filters = new();
    filters.ApplyFacets(UploaderFacets());
    filters.UploaderOptions[0].IsSelected = true;

    filters.Clear();

    Assert.False(filters.HasActiveFilters);
  }

  [Fact]
  public void UploaderTicked_AppliesAtOnce()
  {
    SearchFiltersViewModel filters = new();
    filters.ApplyFacets(UploaderFacets());
    int raised = 0;
    filters.AppliesAtOnceChanged += (_, _) => raised++;

    filters.UploaderOptions[1].IsSelected = true;

    Assert.Equal(1, raised);
  }

  [Fact]
  public void UploaderSelected_DropsOutOfTheNextAnswer_StaysListedWithItsNameAndZero()
  {
    SearchFiltersViewModel filters = new();
    filters.ApplyFacets(UploaderFacets());
    filters.UploaderOptions.Single(o => o.Name == "Sam Patel").IsSelected = true;

    filters.ApplyFacets(UploaderFacets() with { UploadedBy = [new FacetUploader("p-me", "Robin Diaz", true, 1)] });

    Assert.Equal([("Me", (long?)1), ("Sam Patel", 0)], filters.UploaderOptions.Select(o => (o.Label, o.Count)));
  }

  [Fact]
  public void SetCaller_BeforeAnyCounts_ListsMe()
  {
    SearchFiltersViewModel filters = new();
    Guid me = Guid.Parse("00000000-0000-0000-0000-0000000000aa");

    filters.SetCaller(me, "Robin Diaz");

    UploaderFilterOption option = Assert.Single(filters.UploaderOptions);
    Assert.Equal(("Me", me.ToString(), (long?)null), (option.Label, option.PrincipalId, option.Count));
  }

  [Fact]
  public void SetUploadedRange_FromAfterTo_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => new SearchFiltersViewModel().SetUploadedRange(new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 1)));
  }

  [Fact]
  public void ApplyFacets_RoutedCount_ShowsItOnTheToggle()
  {
    SearchFiltersViewModel filters = new();

    filters.ApplyFacets(UploaderFacets() with { RoutedToMe = 7 });

    Assert.Equal("Routed to me (7)", filters.RoutedToMeLabel);
    filters.ApplyFacets(null);
    Assert.Equal("Routed to me", filters.RoutedToMeLabel);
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

  [Fact]
  public void Panel_New_IsClosedAndNotPinned()
  {
    SidePanelState panel = new SearchFiltersViewModel().Panel;

    Assert.False(panel.IsOpen);
    Assert.False(panel.IsPinned);
  }

  [Fact]
  public void ToggleShowAllFileTypes_CountsAnswered_SwitchesTheListWithoutAskingAgain()
  {
    SearchFiltersViewModel filters = new();
    int asked = 0;
    filters.FacetLimitsChanged += (_, _) => asked++;
    filters.AppliesAtOnceChanged += (_, _) => asked++;
    Assert.Equal(SearchFileTypes.All.Count, filters.FileTypeOptions.Count);
    filters.ApplyFacets(UploaderFacets() with { FileTypes = [new FacetFileType("application/pdf", 3)] });
    Assert.Equal(["PDF"], filters.FileTypeOptions.Select(o => o.Label));
    Assert.True(filters.HasMoreFileTypes);
    Assert.Equal("Show all", filters.FileTypesMoreText);

    filters.ToggleShowAllFileTypesCommand.Execute(null);

    Assert.Equal(SearchFileTypes.All.Count, filters.FileTypeOptions.Count);
    Assert.Equal("Show less", filters.FileTypesMoreText);
    filters.ToggleShowAllFileTypesCommand.Execute(null);
    Assert.Equal(["PDF"], filters.FileTypeOptions.Select(o => o.Label));
    Assert.Equal(0, asked);
  }

  [Fact]
  public void ShowLess_HiddenTypeSelected_StaysListedInTheSearchAndItsChip()
  {
    SearchFiltersViewModel filters = new();
    filters.ApplyFacets(UploaderFacets() with { FileTypes = [new FacetFileType("application/pdf", 3)] });
    filters.ToggleShowAllFileTypesCommand.Execute(null);
    Option(filters, "ODP").IsSelected = true;

    filters.ToggleShowAllFileTypesCommand.Execute(null);

    Assert.Equal(["PDF", "ODP"], filters.FileTypeOptions.Select(o => o.Label));
    Assert.Equal(1, filters.ActiveCount);
    Assert.Single(SearchFilterChips.For(filters));
  }

  [Fact]
  public void ApplyFacets_FailedCounts_ShowsEveryTypeWithoutTheLinks()
  {
    SearchFiltersViewModel filters = new();
    filters.ApplyFacets(UploaderFacets() with { FileTypes = [new FacetFileType("application/pdf", 3)] });

    filters.ApplyFacets(null);

    Assert.Equal(SearchFileTypes.All.Count, filters.FileTypeOptions.Count);
    Assert.False(filters.HasMoreFileTypes);
    Assert.False(filters.HasMoreDocumentTypes);
  }
}