using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class SearchFiltersViewModelTests
{
  [Fact]
  public void TryBuild_NothingSet_ReturnsNone()
  {
    SearchFiltersViewModel filters = new();

    bool valid = filters.TryBuild(out SearchFilters built, out string? error);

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

    bool valid = filters.TryBuild(out SearchFilters built, out string? error);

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

    filters.TryBuild(out SearchFilters built, out _);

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

    bool valid = filters.TryBuild(out SearchFilters built, out string? error);

    Assert.False(valid);
    Assert.Equal(SearchFiltersViewModel.DocumentNumberError, error);
    Assert.Same(SearchFilters.None, built);
  }

  [Fact]
  public void TryBuild_TwentyDocumentNumbers_IsValid()
  {
    SearchFiltersViewModel filters = new() { DocumentNumbers = string.Join(",", Enumerable.Range(1, 20)) };

    Assert.True(filters.TryBuild(out SearchFilters built, out _));
    Assert.Equal(20, built.DocumentNumbers.Count);
  }

  [Fact]
  public void TryBuild_TwentyOneDocumentNumbers_ReturnsTheError()
  {
    SearchFiltersViewModel filters = new() { DocumentNumbers = string.Join(" ", Enumerable.Range(1, 21)) };

    Assert.False(filters.TryBuild(out _, out string? error));
    Assert.Equal(SearchFiltersViewModel.TooManyDocumentNumbersError, error);
  }

  [Fact]
  public void TryBuild_UploadFromAfterTo_ReturnsTheError()
  {
    SearchFiltersViewModel filters = new() { UploadedFrom = new DateTime(2026, 12, 2), UploadedTo = new DateTime(2026, 12, 1) };

    Assert.False(filters.TryBuild(out _, out string? error));
    Assert.Equal(SearchFiltersViewModel.UploadedRangeError, error);
  }

  [Fact]
  public void TryBuild_CreatedFromAfterTo_ReturnsTheError()
  {
    SearchFiltersViewModel filters = new() { CreatedFrom = new DateTime(2026, 12, 2), CreatedTo = new DateTime(2026, 12, 1) };

    Assert.False(filters.TryBuild(out _, out string? error));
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

    Assert.True(filters.TryBuild(out SearchFilters built, out _));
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
    Assert.True(filters.TryBuild(out SearchFilters built, out _));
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
}