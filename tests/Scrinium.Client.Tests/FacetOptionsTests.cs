using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class FacetOptionsTests
{
  private static readonly Guid Contract = Guid.Parse("00000000-0000-0000-0000-0000000000c1");
  private static readonly Guid Invoice = Guid.Parse("00000000-0000-0000-0000-0000000000c2");
  private static readonly Guid Memo = Guid.Parse("00000000-0000-0000-0000-0000000000c3");

  private static SearchFacets Facets(
    IReadOnlyList<FacetDocumentType>? types = null,
    IReadOnlyList<FacetFileType>? files = null,
    IReadOnlyList<FacetTag>? tags = null,
    IReadOnlyList<FacetUploader>? uploaders = null) =>
    new(types ?? [], files ?? [], tags ?? [], uploaders ?? [], null, new FacetHistogram("day", "UTC", []), 3);

  private static List<MetadataFilterOption> TypeOptions() =>
  [
    new(Contract, "Contract", isArchived: false),
    new(Invoice, "Invoice", isArchived: false),
    new(Memo, "Memo", isArchived: true),
    new(null, SearchFiltersViewModel.NoTypeName, isArchived: false),
  ];

  // Tags "T01" to "T12", tag n counted n times.
  private static List<MetadataFilterOption> TagOptions(int count = 12) =>
    Enumerable.Range(1, count).Select(n => new MetadataFilterOption(TagId(n), $"T{n:00}", isArchived: false)).ToList();

  private static Guid TagId(int n) => new(n, 0, 0, new byte[8]);

  private static SearchFacets TagCounts(int count = 12) => Facets(tags: Enumerable.Range(1, count).Select(n => new FacetTag(TagId(n), n)).ToList());

  private static UploaderFilterOption Create(FacetUploader uploader) => new(uploader.PrincipalId, uploader.DisplayName, uploader.IsMe);

  [Fact]
  public void DocumentTypes_ShortList_KeepsEveryActiveTypeWithZeroAndNoTypeLast()
  {
    List<MetadataFilterOption> options = [new(null, SearchFiltersViewModel.NoTypeName, isArchived: false), .. TypeOptions().Take(2)];

    IReadOnlyList<MetadataFilterOption> rows = FacetOptions.DocumentTypes(options, showArchived: false, Facets(types: [new FacetDocumentType(Contract, 402), new FacetDocumentType(null, 7)]), showAll: true).Rows;

    Assert.Equal([("Contract", (long?)402), ("Invoice", 0), ("No type", 7)], rows.Select(r => (r.Name, r.Count)));
  }

  [Fact]
  public void DocumentTypes_Archived_ShownAndCountedOnlyWithShowArchivedOrSelected()
  {
    List<MetadataFilterOption> options = TypeOptions();
    SearchFacets facets = Facets(types: [new FacetDocumentType(Memo, 3)]);

    IReadOnlyList<MetadataFilterOption> hidden = FacetOptions.DocumentTypes(options, showArchived: false, facets, showAll: true).Rows;
    IReadOnlyList<MetadataFilterOption> shown = FacetOptions.DocumentTypes(options, showArchived: true, facets, showAll: true).Rows;
    options[2].IsSelected = true;
    IReadOnlyList<MetadataFilterOption> selected = FacetOptions.DocumentTypes(options, showArchived: false, facets, showAll: true).Rows;

    Assert.DoesNotContain(hidden, o => o.Name == "Memo");
    Assert.Equal(3, shown.Single(o => o.Name == "Memo").Count);
    Assert.Contains(selected, o => o.Name == "Memo");
  }

  [Fact]
  public void FileTypes_ShortList_EveryTypeCountedWithZeroWhenAbsent()
  {
    List<SearchFileTypeOption> options = SearchFileTypes.All.Select(t => new SearchFileTypeOption(t)).ToList();
    string pdf = options[0].FileType.ContentType;

    FacetOptions.FileTypes(options, Facets(files: [new FacetFileType(pdf, 1284)]), showAll: true);

    Assert.Equal(1284, options[0].Count);
    Assert.Equal(1284L.ToString("N0", System.Globalization.CultureInfo.CurrentCulture), options[0].CountText);
    Assert.All(options.Skip(1), o => Assert.Equal(0, o.Count));
    Assert.Equal(15, options.Count);
  }

  private static List<SearchFileTypeOption> FileOptions() => SearchFileTypes.All.Select(t => new SearchFileTypeOption(t)).ToList();

  // Counts for the first types of SearchFileTypes.All, in that order.
  private static SearchFacets FileCounts(params long[] counts) =>
    Facets(files: counts.Select((c, i) => new FacetFileType(SearchFileTypes.All[i].ContentType, c)).ToList());

  [Fact]
  public void FileTypes_SevenWithDocuments_ShowsTheTopFiveInListOrderWithTiesByListOrder()
  {
    List<SearchFileTypeOption> options = FileOptions();

    FacetRows<SearchFileTypeOption> rows = FacetOptions.FileTypes(options, FileCounts(2, 9, 1, 30, 2, 2, 8), showAll: false);

    Assert.Equal([options[0], options[1], options[3], options[4], options[6]], rows.Rows);
    Assert.True(rows.HasMore);
  }

  [Fact]
  public void FileTypes_SelectedOutsideTheTop_IsKeptEvenWithoutDocuments()
  {
    List<SearchFileTypeOption> options = FileOptions();
    options[14].IsSelected = true;
    options[0].IsSelected = true;

    FacetRows<SearchFileTypeOption> rows = FacetOptions.FileTypes(options, FileCounts(6, 5, 4, 3, 2, 1), showAll: false);

    Assert.Equal([.. options.Take(5), options[14]], rows.Rows);
  }

  [Fact]
  public void FileTypes_ShowAll_ListsEveryTypeAndStillOffersShowLess()
  {
    List<SearchFileTypeOption> options = FileOptions();

    FacetRows<SearchFileTypeOption> rows = FacetOptions.FileTypes(options, FileCounts(3), showAll: true);

    Assert.Equal(options, rows.Rows);
    Assert.True(rows.HasMore);
  }

  [Fact]
  public void DocumentTypes_ExactlyFiveWithDocuments_ShowsAllWithoutALink()
  {
    List<MetadataFilterOption> options = [.. TagOptions(4), new(null, SearchFiltersViewModel.NoTypeName, isArchived: false)];
    SearchFacets facets = Facets(types: [.. Enumerable.Range(1, 4).Select(n => new FacetDocumentType(TagId(n), n)), new FacetDocumentType(null, 1)]);

    FacetRows<MetadataFilterOption> rows = FacetOptions.DocumentTypes(options, showArchived: false, facets, showAll: false);

    Assert.Equal(options, rows.Rows);
    Assert.False(rows.HasMore);
  }

  [Fact]
  public void DocumentTypes_ManyTypes_ShowsTheTopFiveAndLeavesOutNoTypeWithFewDocuments()
  {
    List<MetadataFilterOption> options = [new(null, SearchFiltersViewModel.NoTypeName, isArchived: false), .. TagOptions(8)];
    SearchFacets facets = Facets(types: [.. Enumerable.Range(1, 8).Select(n => new FacetDocumentType(TagId(n), n * 10)), new FacetDocumentType(null, 1)]);

    FacetRows<MetadataFilterOption> rows = FacetOptions.DocumentTypes(options, showArchived: false, facets, showAll: false);
    FacetRows<MetadataFilterOption> all = FacetOptions.DocumentTypes(options, showArchived: false, facets, showAll: true);

    Assert.Equal(["T04", "T05", "T06", "T07", "T08"], rows.Rows.Select(r => r.Name));
    Assert.True(rows.HasMore);
    Assert.Equal(9, all.Rows.Count);
    Assert.Equal(SearchFiltersViewModel.NoTypeName, all.Rows[^1].Name);
  }

  [Fact]
  public void AllLists_NoAnswerYet_CountsAreNullAndEveryOptionIsListed()
  {
    List<MetadataFilterOption> types = TypeOptions();
    List<MetadataFilterOption> tags = TagOptions();
    List<SearchFileTypeOption> files = SearchFileTypes.All.Select(t => new SearchFileTypeOption(t)).ToList();
    UploaderFilterOption me = new("p-me", "Robin Diaz", isMe: true);

    IReadOnlyList<MetadataFilterOption> typeRows = FacetOptions.DocumentTypes(types, showArchived: false, null, showAll: false).Rows;
    FacetRows<MetadataFilterOption> tagRows = FacetOptions.Tags(tags, showArchived: false, null, showAll: false);
    FacetRows<SearchFileTypeOption> fileRows = FacetOptions.FileTypes(files, null, showAll: false);
    FacetRows<UploaderFilterOption> uploaderRows = FacetOptions.Uploaders([me], null, showAll: false, Create);

    Assert.All(typeRows, o => Assert.Null(o.Count));
    Assert.Equal(12, tagRows.Rows.Count);
    Assert.All(tagRows.Rows, o => Assert.Null(o.Count));
    Assert.False(tagRows.HasMore);
    Assert.All(files, o => Assert.Equal(string.Empty, o.CountText));
    Assert.Equal(files, fileRows.Rows);
    Assert.False(fileRows.HasMore);
    Assert.Equal([me], uploaderRows.Rows);
    Assert.Null(me.Count);
  }

  [Fact]
  public void Tags_TwelveCounted_TopTenByCountAndMoreToShow()
  {
    FacetRows<MetadataFilterOption> rows = FacetOptions.Tags(TagOptions(), showArchived: false, TagCounts(), showAll: false);

    Assert.Equal(Enumerable.Range(3, 10).Reverse().Select(n => $"T{n:00}"), rows.Rows.Select(r => r.Name));
    Assert.True(rows.HasMore);
  }

  [Fact]
  public void Tags_ShowAll_EveryCountedTagAndNothingMore()
  {
    List<MetadataFilterOption> options = TagOptions(13);

    FacetRows<MetadataFilterOption> rows = FacetOptions.Tags(options, showArchived: false, TagCounts(12), showAll: true);

    Assert.Equal(12, rows.Rows.Count);
    Assert.DoesNotContain(rows.Rows, r => r.Name == "T13");
    Assert.False(rows.HasMore);
  }

  [Fact]
  public void Tags_FewerThanTheTop_NothingMore()
  {
    FacetRows<MetadataFilterOption> rows = FacetOptions.Tags(TagOptions(4), showArchived: false, TagCounts(3), showAll: false);

    Assert.Equal(["T03", "T02", "T01"], rows.Rows.Select(r => r.Name));
    Assert.False(rows.HasMore);
  }

  [Fact]
  public void Tags_SelectedOutsideTheTop_KeptWithZero()
  {
    List<MetadataFilterOption> options = TagOptions(13);
    options[12].IsSelected = true;

    FacetRows<MetadataFilterOption> rows = FacetOptions.Tags(options, showArchived: false, TagCounts(12), showAll: false);

    Assert.Equal(11, rows.Rows.Count);
    Assert.Equal(("T13", (long?)0), (rows.Rows[^1].Name, rows.Rows[^1].Count));
  }

  [Fact]
  public void Tags_Archived_OnlyWhenShown()
  {
    List<MetadataFilterOption> options = [new(TagId(1), "Old", isArchived: true), new(TagId(2), "New", isArchived: false)];
    SearchFacets facets = Facets(tags: [new FacetTag(TagId(1), 5), new FacetTag(TagId(2), 1)]);

    Assert.Equal(["New"], FacetOptions.Tags(options, showArchived: false, facets, showAll: false).Rows.Select(r => r.Name));
    Assert.Equal(["Old", "New"], FacetOptions.Tags(options, showArchived: true, facets, showAll: false).Rows.Select(r => r.Name));
  }

  [Fact]
  public void Uploaders_MeWithZero_StillFirst()
  {
    SearchFacets facets = Facets(uploaders: [new FacetUploader("p-2", "Sam Patel", false, 40), new FacetUploader("p-me", "Robin Diaz", true, 0), new FacetUploader("p-3", "Jordan Lee", false, 12)]);

    FacetRows<UploaderFilterOption> rows = FacetOptions.Uploaders([], facets, showAll: false, Create);

    Assert.Equal([("Me", (long?)0), ("Sam Patel", 40), ("Jordan Lee", 12)], rows.Rows.Select(r => (r.Label, r.Count)));
    Assert.False(rows.HasMore);
  }

  [Fact]
  public void Uploaders_SelectedPersonDroppedOut_KeptWithTheirNameAndZero()
  {
    UploaderFilterOption jordan = new("p-3", "Jordan Lee", isMe: false) { IsSelected = true };
    SearchFacets facets = Facets(uploaders: [new FacetUploader("p-me", "Robin Diaz", true, 2), new FacetUploader("p-2", "Sam Patel", false, 5)]);

    FacetRows<UploaderFilterOption> rows = FacetOptions.Uploaders([jordan], facets, showAll: false, Create);

    Assert.Equal([("Me", (long?)2), ("Sam Patel", 5), ("Jordan Lee", 0)], rows.Rows.Select(r => (r.Label, r.Count)));
    Assert.Same(jordan, rows.Rows[^1]);
  }

  [Fact]
  public void Uploaders_TenOthersAnswered_MoreToShow()
  {
    List<FacetUploader> answered = Enumerable.Range(1, 10).Select(n => new FacetUploader($"p-{n}", $"Person {n:00}", false, n)).ToList();

    FacetRows<UploaderFilterOption> rows = FacetOptions.Uploaders([], Facets(uploaders: answered), showAll: false, Create);

    Assert.Equal(10, rows.Rows.Count);
    Assert.True(rows.HasMore);
    Assert.False(FacetOptions.Uploaders([], Facets(uploaders: answered), showAll: true, Create).HasMore);
  }

  [Fact]
  public void Uploaders_NoAnswer_MeAndTheSelectedWithoutCounts()
  {
    UploaderFilterOption me = new("p-me", "Robin Diaz", isMe: true) { Count = 4 };
    UploaderFilterOption sam = new("p-2", "Sam Patel", isMe: false) { IsSelected = true };
    UploaderFilterOption other = new("p-3", "Jordan Lee", isMe: false);

    FacetRows<UploaderFilterOption> rows = FacetOptions.Uploaders([sam, other, me], null, showAll: false, Create);

    Assert.Equal([me, sam], rows.Rows);
    Assert.All(rows.Rows, r => Assert.Null(r.Count));
  }

  [Theory]
  [InlineData(false, FacetOptions.TopCount)]
  [InlineData(true, FacetOptions.ShowAllLimit)]
  public void Limit_ShowAll_AsksForUpTo200(bool showAll, int expected)
  {
    Assert.Equal(expected, FacetOptions.Limit(showAll));
  }
}