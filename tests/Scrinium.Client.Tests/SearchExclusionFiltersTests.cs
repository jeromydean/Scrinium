using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// SEARCH-23: options that can be left out, Any / All for tags and "No tags".
public sealed class SearchExclusionFiltersTests
{
  private static readonly DateOnly Today = new(2026, 12, 30);
  private static readonly DocumentTypeSummary Invoice = new(Guid.NewGuid(), "Invoice", null, false);
  private static readonly DocumentTypeSummary Receipt = new(Guid.NewGuid(), "Receipt", null, false);
  private static readonly DocumentTypeSummary Memo = new(Guid.NewGuid(), "Memo", null, true);
  private static readonly TagSummary Finance = new(Guid.NewGuid(), "Finance", "teal", null, false);
  private static readonly TagSummary Legal = new(Guid.NewGuid(), "Legal", "purple", null, false);
  private static readonly TagSummary Paid = new(Guid.NewGuid(), "Paid", "red", null, false);
  private static readonly StatusSummary Review = new(Guid.NewGuid(), "In review", null, StatusCategories.InProgress, false);
  private static readonly StatusSummary Waiting = new(Guid.NewGuid(), "Waiting", null, StatusCategories.InProgress, false);
  private static readonly Guid Me = Guid.NewGuid();

  private static SearchFiltersViewModel Filters()
  {
    SearchFiltersViewModel filters = new();
    filters.SetLists([Invoice, Receipt, Memo], [Finance, Legal, Paid], statuses: [Review, Waiting]);
    filters.SetCaller(Me, "Robin Diaz");
    return filters;
  }

  private static SearchFilters Build(SearchFiltersViewModel filters)
  {
    Assert.True(filters.TryBuild(Today, out SearchFilters built, out _));
    return built;
  }

  private static MetadataFilterOption Type(SearchFiltersViewModel filters, string name) => filters.DocumentTypeOptions.Single(o => o.Name == name);

  private static MetadataFilterOption Tag(SearchFiltersViewModel filters, string name) => filters.TagOptions.Single(o => o.Name == name);

  private static string Chip(SearchFiltersViewModel filters) => Assert.Single(SearchFilterChips.For(filters)).Text;

  private static SearchFacets Facets(long untagged = 0, params FacetTag[] tags) =>
    new([new FacetDocumentType(Invoice.Id, 5), new FacetDocumentType(Receipt.Id, 3)], [], tags, [], null, new FacetHistogram("day", "UTC", []), 1) { Untagged = untagged };

  [Theory]
  [InlineData(FilterOptionState.Off, FilterOptionState.Picked)]
  [InlineData(FilterOptionState.Picked, FilterOptionState.Off)]
  [InlineData(FilterOptionState.LeftOut, FilterOptionState.Off)]
  public void Toggle_EachState_NeverPicksALeftOutOption(FilterOptionState before, FilterOptionState after)
  {
    MetadataFilterOption option = new(Guid.NewGuid(), "Receipt", isArchived: false) { State = before };

    option.ToggleCommand.Execute(null);

    Assert.Equal(after, option.State);
  }

  [Theory]
  [InlineData(FilterOptionState.Off, FilterOptionState.LeftOut)]
  [InlineData(FilterOptionState.Picked, FilterOptionState.LeftOut)]
  [InlineData(FilterOptionState.LeftOut, FilterOptionState.Off)]
  public void ToggleExcluded_EachState_LeavesOutOrStops(FilterOptionState before, FilterOptionState after)
  {
    MetadataFilterOption option = new(Guid.NewGuid(), "Receipt", isArchived: false) { State = before };

    option.ToggleExcludedCommand.Execute(null);

    Assert.Equal(after, option.State);
  }

  [Fact]
  public void State_LeftOut_SaysSoAndHasNoCount()
  {
    MetadataFilterOption option = new(Guid.NewGuid(), "Receipt", isArchived: false) { Count = 4 };

    option.State = FilterOptionState.LeftOut;
    option.ShowCount(7);

    Assert.Equal((null, "Receipt, left out,", "Put back", "Stop leaving out Receipt"), (option.Count, option.AccessibleLabel, option.ExcludeText, option.ExcludeName));
    Assert.False(option.IsSelected);
    Assert.False(option.IsChecked);
  }

  [Fact]
  public void State_LeftOutThenOff_ShowsNoCountUntilTheNextOnesArrive()
  {
    SearchFiltersViewModel filters = Filters();
    filters.ApplyFacets(Facets());
    Type(filters, "Receipt").State = FilterOptionState.LeftOut;
    filters.ApplyFacets(Facets());

    Type(filters, "Receipt").State = FilterOptionState.Off;
    Assert.Null(Type(filters, "Receipt").Count);

    filters.ApplyFacets(Facets());
    Assert.Equal(3, Type(filters, "Receipt").Count);
  }

  [Fact]
  public void TryBuild_ValueLeftOutInEveryList_SendsThemAsExclusions()
  {
    SearchFiltersViewModel filters = Filters();
    string dana = Guid.NewGuid().ToString();
    string team = Guid.NewGuid().ToString();
    Type(filters, "Receipt").State = FilterOptionState.LeftOut;
    Type(filters, "No type").State = FilterOptionState.LeftOut;
    Tag(filters, "Paid").State = FilterOptionState.LeftOut;
    filters.NoTags.State = FilterOptionState.LeftOut;
    filters.FileTypes[0].State = FilterOptionState.LeftOut;
    filters.AddUploaderFilter(dana, "Dana Reed", isMe: false, FilterOptionState.LeftOut);
    filters.AddAuthorFilter("Alex Morgan", FilterOptionState.LeftOut);
    filters.Status.Add(Review.Id, Review.Name, Review.Category, FilterOptionState.LeftOut);
    filters.Status.NoStatus.State = FilterOptionState.LeftOut;
    filters.AssignedTo.Add(team, "Intake", isMe: false, FilterOptionState.LeftOut);
    filters.AssignedTo.Unassigned.State = FilterOptionState.LeftOut;

    SearchFilters built = Build(filters);

    Assert.Equal([Receipt.Id], built.Excluded.DocumentTypeIds);
    Assert.True(built.Excluded.Untyped);
    Assert.Equal([Paid.Id], built.Excluded.TagIds);
    Assert.True(built.Excluded.Untagged);
    Assert.Equal([filters.FileTypes[0].FileType.ContentType], built.Excluded.ContentTypes);
    Assert.Equal([dana], built.Excluded.UploadedBy);
    Assert.Equal(["Alex Morgan"], built.Excluded.AuthorNames);
    Assert.Equal([Review.Id], built.Excluded.StatusIds);
    Assert.True(built.Excluded.NoStatus);
    Assert.Equal([team], built.Excluded.AssignedTo);
    Assert.True(built.Excluded.Unassigned);
    Assert.Empty(built.DocumentTypeIds);
    Assert.Empty(built.TagIds);
    Assert.Empty(built.ContentTypes);
    Assert.False(built.IncludeUntyped || built.IncludeUntagged || built.IncludeNoStatus || built.IncludeUnassigned || built.AllTags);
    Assert.Equal(7, filters.ActiveCount);
  }

  [Fact]
  public void Clear_ValuesLeftOutAndAny_TurnsEverythingOffAndGoesBackToAll()
  {
    SearchFiltersViewModel filters = Filters();
    Type(filters, "Receipt").State = FilterOptionState.LeftOut;
    filters.NoTags.State = FilterOptionState.LeftOut;
    filters.FileTypes[0].State = FilterOptionState.LeftOut;
    filters.AddAuthorFilter("Alex Morgan", FilterOptionState.LeftOut);
    filters.UploaderOptions[0].State = FilterOptionState.LeftOut;
    filters.Status.NoStatus.State = FilterOptionState.LeftOut;
    filters.AssignedTo.Unassigned.State = FilterOptionState.LeftOut;
    filters.MatchAllTags = false;

    filters.Clear();

    Assert.False(filters.HasActiveFilters);
    Assert.True(filters.MatchAllTags);
    Assert.Equal(SearchFilters.None, Build(filters));
  }

  [Fact]
  public void SetLists_Reloaded_KeepsLeftOutValuesAlsoWhenTheListsNoLongerHaveThem()
  {
    SearchFiltersViewModel filters = Filters();
    Type(filters, "Receipt").State = FilterOptionState.LeftOut;
    Tag(filters, "Paid").State = FilterOptionState.LeftOut;
    filters.Status.Add(Review.Id, Review.Name, Review.Category, FilterOptionState.LeftOut);
    filters.NoTags.State = FilterOptionState.LeftOut;
    int applied = 0;
    filters.AppliesAtOnceChanged += (_, _) => applied++;

    filters.SetLists([Invoice, Receipt], [Finance], statuses: [Waiting]);

    SearchExclusions excluded = Build(filters).Excluded;
    Assert.Equal([Receipt.Id], excluded.DocumentTypeIds);
    Assert.Equal([Paid.Id], excluded.TagIds);
    Assert.Equal([Review.Id], excluded.StatusIds);
    Assert.True(excluded.Untagged);
    Assert.Equal(0, applied);
  }

  [Fact]
  public void DocumentTypeOptions_ArchivedTypeLeftOut_StaysListed()
  {
    SearchFiltersViewModel filters = Filters();
    filters.ShowArchived = true;
    Type(filters, "Memo").State = FilterOptionState.LeftOut;

    filters.ShowArchived = false;

    Assert.Contains(filters.DocumentTypeOptions, o => o.Name == "Memo");
  }

  [Fact]
  public void TagOptions_LeftOutTag_ComesAfterTheCountedOnesAndDoesntUseUpTheTopTen()
  {
    SearchFiltersViewModel filters = new();
    List<TagSummary> tags = Enumerable.Range(0, 12).Select(i => new TagSummary(Guid.NewGuid(), "T" + (char)('A' + i), "teal", null, false)).ToList();
    filters.SetLists([], tags);
    filters.TagOptions[0].State = FilterOptionState.LeftOut;

    filters.ApplyFacets(Facets(0, tags.Skip(1).Select((t, i) => new FacetTag(t.Id, 20 - i)).ToArray()));

    Assert.Equal(11, filters.TagOptions.Count);
    Assert.Equal("TB", filters.TagOptions[0].Name);
    Assert.Equal(("TA", null), (filters.TagOptions[^1].Name, filters.TagOptions[^1].Count));
  }

  [Fact]
  public void FileTypeGroup_LeftOut_LeavesOutAllItsTypesAndTheGroupReadsByItsName()
  {
    SearchFiltersViewModel filters = Filters();
    FileTypeGroupOption group = filters.FileTypeGroups.First(g => g.CanExpand);

    group.ToggleExcludedCommand.Execute(null);

    Assert.All(group.Types, t => Assert.True(t.IsExcluded));
    Assert.True(group.IsExcluded);
    Assert.False(group.IsChecked);
    Assert.Equal("File: not " + group.Label, Chip(filters));

    group.Types[0].ToggleCommand.Execute(null);
    Assert.False(group.IsExcluded);
    Assert.Null(group.IsChecked);

    group.ToggleCommand.Execute(null);
    Assert.All(group.Types, t => Assert.False(t.IsSet));
  }

  [Fact]
  public void StatusCategory_LeftOut_SendsTheCategoryWithOneChange()
  {
    SearchFiltersViewModel filters = Filters();
    StatusCategoryOption category = filters.Status.Categories.Single(c => c.Category == StatusCategories.InProgress);
    int applied = 0;
    filters.AppliesAtOnceChanged += (_, _) => applied++;

    category.ToggleExcludedCommand.Execute(null);

    Assert.Equal(1, applied);
    Assert.Equal([StatusCategories.InProgress], Build(filters).Excluded.StatusCategories);
    Assert.Empty(Build(filters).Excluded.StatusIds);
    Assert.Equal("Status: not In progress", Chip(filters));
  }

  [Fact]
  public void StatusCategory_OneStatusOfAPickedCategoryLeftOut_KeepsTheOthersPickedOneByOne()
  {
    SearchFiltersViewModel filters = Filters();
    StatusCategoryOption category = filters.Status.Categories.Single(c => c.Category == StatusCategories.InProgress);
    category.ToggleCommand.Execute(null);

    category.Statuses.Single(s => s.Id == Review.Id).ToggleExcludedCommand.Execute(null);

    SearchFilters built = Build(filters);
    Assert.Empty(built.StatusCategories);
    Assert.Equal([Waiting.Id], built.StatusIds);
    Assert.Equal([Review.Id], built.Excluded.StatusIds);
    Assert.Null(category.IsChecked);
  }

  [Fact]
  public void StatusFilter_OnlyLeftOutAndNoStatusUsed_StaysVisible()
  {
    SearchFiltersViewModel filters = Filters();
    Assert.False(filters.IsStatusVisible);

    filters.Status.NoStatus.State = FilterOptionState.LeftOut;

    Assert.True(filters.IsStatusVisible);
  }

  [Fact]
  public void NoTags_Picked_UnpicksTheTagsAndKeepsLeftOutOnes_InOneChange()
  {
    SearchFiltersViewModel filters = Filters();
    Tag(filters, "Finance").IsSelected = true;
    Tag(filters, "Legal").IsSelected = true;
    Tag(filters, "Paid").State = FilterOptionState.LeftOut;
    int applied = 0;
    filters.AppliesAtOnceChanged += (_, _) => applied++;

    filters.NoTags.ToggleCommand.Execute(null);

    SearchFilters built = Build(filters);
    Assert.Empty(built.TagIds);
    Assert.False(built.AllTags);
    Assert.True(built.IncludeUntagged);
    Assert.Equal([Paid.Id], built.Excluded.TagIds);
    Assert.Equal(1, applied);
  }

  [Fact]
  public void Tag_PickedWhileNoTagsIsPicked_UnpicksNoTagsInOneChange()
  {
    SearchFiltersViewModel filters = Filters();
    filters.NoTags.IsSelected = true;
    int applied = 0;
    filters.AppliesAtOnceChanged += (_, _) => applied++;

    Tag(filters, "Finance").ToggleCommand.Execute(null);

    Assert.False(filters.NoTags.IsSet);
    Assert.Equal([Finance.Id], Build(filters).TagIds);
    Assert.Equal(1, applied);
  }

  [Fact]
  public void NoTags_LeftOut_KeepsThePickedTags()
  {
    SearchFiltersViewModel filters = Filters();
    Tag(filters, "Finance").IsSelected = true;

    filters.NoTags.ToggleExcludedCommand.Execute(null);

    Assert.True(Tag(filters, "Finance").IsSelected);
    Assert.True(Build(filters).Excluded.Untagged);
  }

  [Fact]
  public void NoTags_Facets_ShowsUntaggedAndHidesWithoutTags()
  {
    SearchFiltersViewModel filters = Filters();
    Assert.True(filters.IsNoTagsVisible);

    filters.ApplyFacets(Facets(untagged: 8));
    Assert.Equal(8, filters.NoTags.Count);

    filters.TagFind.Text = "fin";
    Assert.False(filters.IsNoTagsVisible);

    filters.TagFind.Text = null;
    filters.SetLists([], []);
    Assert.False(filters.IsNoTagsVisible);
  }

  [Fact]
  public void MatchAllTags_Default_IsAllAlsoWithOneTag()
  {
    SearchFiltersViewModel filters = Filters();
    Assert.False(Build(filters).AllTags);

    Tag(filters, "Finance").IsSelected = true;
    Assert.True(Build(filters).AllTags);

    filters.IsAnyTag = true;
    Assert.False(Build(filters).AllTags);
  }

  [Fact]
  public void MatchAllTags_Switched_SearchesOnlyWhileTagsArePicked()
  {
    SearchFiltersViewModel filters = Filters();
    int applied = 0;
    filters.AppliesAtOnceChanged += (_, _) => applied++;

    filters.MatchAllTags = false;
    Assert.Equal(0, applied);

    Tag(filters, "Finance").IsSelected = true;
    filters.MatchAllTags = true;
    Assert.Equal(2, applied);
  }

  [Fact]
  public void Words_PickedAndLeftOut_ChipNamesBothAndTheButtonCountsThem()
  {
    SearchFiltersViewModel filters = Filters();
    QuickFiltersViewModel quick = new(filters);
    Type(filters, "Receipt").State = FilterOptionState.LeftOut;
    Assert.Equal(("Type: not Receipt", "Type: not Receipt"), (Chip(filters), quick.Type.Text));

    Type(filters, "Invoice").IsSelected = true;
    Assert.Equal(("Type: Invoice, not Receipt", "Type: 2"), (Chip(filters), quick.Type.Text));
  }

  [Fact]
  public void Words_SeveralTags_SayHowTheyCombine()
  {
    SearchFiltersViewModel filters = Filters();
    QuickFiltersViewModel quick = new(filters);
    Tag(filters, "Finance").IsSelected = true;
    Assert.Equal("Tag: Finance", Chip(filters));

    Tag(filters, "Legal").IsSelected = true;
    Assert.Equal(("All tags: Finance, Legal", "Tags: 2"), (Chip(filters), quick.Tags.Text));

    filters.MatchAllTags = false;
    Assert.Equal("Any tag: Finance, Legal", Chip(filters));
  }

  [Fact]
  public void Words_NoneRows_ReadAsTheirMeaning()
  {
    SearchFiltersViewModel filters = Filters();
    QuickFiltersViewModel quick = new(filters);

    filters.NoTags.IsSelected = true;
    Assert.Equal(("Tag: No tags", "Tags: No tags"), (Chip(filters), quick.Tags.Text));

    filters.NoTags.State = FilterOptionState.LeftOut;
    Assert.Equal(("Tag: has a tag", "Tags: has a tag"), (Chip(filters), quick.Tags.Text));

    filters.Clear();
    Type(filters, "No type").State = FilterOptionState.LeftOut;
    Assert.Equal(("Type: has a type", "Type: has a type"), (Chip(filters), quick.Type.Text));

    filters.Clear();
    filters.Status.NoStatus.State = FilterOptionState.LeftOut;
    Assert.Equal(("Status: has a status", "Status: has a status"), (Chip(filters), quick.Status.Text));

    filters.Clear();
    filters.AssignedTo.Unassigned.State = FilterOptionState.LeftOut;
    Assert.Equal(("Assigned to: anyone", "Assigned to: anyone"), (Chip(filters), quick.AssignedTo.Text));
  }

  [Fact]
  public void AddFilter_Only_ReplacesThatFiltersValuesAndKeepsTheOthers()
  {
    SearchFiltersViewModel filters = Filters();
    Type(filters, "Invoice").IsSelected = true;
    Tag(filters, "Finance").IsSelected = true;
    Tag(filters, "Paid").State = FilterOptionState.LeftOut;

    filters.AddFilter(FilterLink.ForTag(Legal.Id, "Legal", "purple") with { Action = FilterLinkAction.Only });

    SearchFilters built = Build(filters);
    Assert.Equal([Legal.Id], built.TagIds);
    Assert.Empty(built.Excluded.TagIds);
    Assert.Equal([Invoice.Id], built.DocumentTypeIds);
  }

  public static TheoryData<FilterLink> EveryLink => new(
    FilterLink.ForTag(Finance.Id, "Finance", "teal"),
    new FilterLink(SearchFilterKind.DocumentType, "Receipt", Receipt.Id.ToString()),
    FilterLink.ForStatus(Review.Id, "In review", StatusCategories.InProgress),
    FilterLink.ForAssignee(Guid.NewGuid(), "Dana Reed"),
    new FilterLink(SearchFilterKind.Author, "Alex Morgan", "Alex Morgan"),
    new FilterLink(SearchFilterKind.UploadedBy, "Dana Reed", Guid.NewGuid().ToString()));

  [Theory]
  [MemberData(nameof(EveryLink))]
  public void AddFilter_LeaveOut_LeavesTheValueOut(FilterLink link)
  {
    SearchFiltersViewModel filters = Filters();

    filters.AddFilter(link with { Action = FilterLinkAction.LeaveOut });

    Assert.EndsWith(": not " + link.Text, Chip(filters), StringComparison.Ordinal);
    Assert.Equal(("Show only " + link.Text, "Leave out " + link.Text), (link.OnlyText, link.LeaveOutText));
  }
}