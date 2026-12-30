using Microsoft.Extensions.Primitives;
using Scrinium.API.Endpoints;
using Scrinium.Core.Models;

namespace Scrinium.API.Tests;

public sealed class SearchRequestParserTests
{
  [Fact]
  public void TryParse_NoParameters_BlankQueryDefaultPageAndNoFilters()
  {
    SheetSearchRequest request = Parse([]);

    Assert.Equal(string.Empty, request.Query);
    Assert.Equal(0, request.Offset);
    Assert.Equal(20, request.Limit);
    SheetSearchFilters filters = request.Filters;
    Assert.Empty(filters.DocumentNumbers);
    Assert.Empty(filters.ContentTypes);
    Assert.Empty(filters.UploadedBy);
    Assert.Empty(filters.FileMeta);
    Assert.Null(filters.FileName);
    Assert.Null(filters.Author);
    Assert.Null(filters.CreatedFrom);
    Assert.Null(filters.CreatedTo);
    Assert.Null(filters.UploadedFrom);
    Assert.Null(filters.UploadedTo);
    Assert.Empty(filters.DocumentTypeIds);
    Assert.False(filters.IncludeUntyped);
    Assert.Empty(filters.TagIds);
  }

  [Theory]
  [InlineData(null, false)]
  [InlineData("document", false)]
  [InlineData("page", true)]
  public void TryParse_Scope_SaysWhetherEveryWordMustBeOnOnePage(string? scope, bool expected)
  {
    SheetSearchRequest request = scope is null ? Parse([]) : Parse([("scope", scope)]);

    Assert.Equal(expected, request.WithinOnePage);
  }

  [Fact]
  public void TryParse_UnknownScope_IsAnError()
  {
    Dictionary<string, StringValues> query = new(StringComparer.OrdinalIgnoreCase) { ["scope"] = "sheet" };

    Assert.False(SearchRequestParser.TryParse(query, out _, out string? errorMessage));
    Assert.Equal(SearchRequestParser.ScopeError, errorMessage);
  }

  [Fact]
  public void TryParse_DocumentTypesAndTags_ReadsEveryRepeatedId()
  {
    Guid typeA = Guid.NewGuid();
    Guid typeB = Guid.NewGuid();
    Guid tagA = Guid.NewGuid();
    Guid tagB = Guid.NewGuid();

    SheetSearchFilters filters = Parse(
    [
      ("documentType", typeA.ToString()),
      ("documentType", typeB.ToString()),
      ("tag", tagA.ToString()),
      ("tag", tagB.ToString()),
    ]).Filters;

    Assert.Equal([typeA, typeB], filters.DocumentTypeIds);
    Assert.False(filters.IncludeUntyped);
    Assert.Equal([tagA, tagB], filters.TagIds);
  }

  [Theory]
  [InlineData("none")]
  [InlineData("NONE")]
  public void TryParse_DocumentTypeNone_IncludesUntypedDocuments(string value)
  {
    Guid type = Guid.NewGuid();

    SheetSearchFilters filters = Parse([("documentType", value), ("documentType", type.ToString())]).Filters;

    Assert.True(filters.IncludeUntyped);
    Assert.Equal([type], filters.DocumentTypeIds);
  }

  [Theory]
  [InlineData("documentType", "contract")]
  [InlineData("tag", "nobody")]
  [InlineData("tag", "finance")]
  public void TryParse_FilterIdNotAGuid_ReturnsAnError(string name, string value)
  {
    AssertInvalid([(name, value)], name);
  }

  [Fact]
  public void TryParse_UnknownIds_AreNotErrors()
  {
    Guid unknown = Guid.NewGuid();

    Assert.Equal([unknown], Parse([("tag", unknown.ToString())]).Filters.TagIds);
  }

  [Theory]
  [InlineData("true", true)]
  [InlineData("False", false)]
  public void TryParse_RoutedToMe_IsRead(string value, bool expected)
  {
    SheetSearchFilters filters = Parse([("routedToMe", value)]).Filters;

    Assert.Equal((expected, 0), (filters.RoutedToMe, filters.RoutedTagIds.Count));
  }

  [Theory]
  [InlineData(null, "UTC")]
  [InlineData("  ", "UTC")]
  [InlineData("Europe/Berlin", "Europe/Berlin")]
  [InlineData("W. Europe Standard Time", "Europe/Berlin")]
  public void TryParse_Tz_ReadAsIanaId(string? tz, string expected)
  {
    SheetSearchRequest request = Parse(tz is null ? [] : [("tz", tz)]);

    Assert.Equal(expected, request.TimeZoneId);
  }

  [Theory]
  [InlineData("Mars/Olympus")]
  [InlineData("not-a-zone")]
  public void TryParse_UnknownTz_FailsWithTheSharedMessage(string tz)
  {
    Assert.False(SearchRequestParser.TryParse(Query([("tz", tz)]), out SheetSearchRequest? _, out string? errorMessage));
    Assert.Equal(TimeZoneParameter.BadTimeZoneDetail, errorMessage);
  }

  [Fact]
  public void TryParse_RoutedToMeNotABoolean_Fails()
  {
    Assert.False(SearchRequestParser.TryParse(Query([("routedToMe", "yes")]), out SheetSearchRequest? _, out string? errorMessage));
    Assert.Equal(SearchRequestParser.RoutedToMeError, errorMessage);
  }

  [Fact]
  public void TryParse_QueryAndPaging_AreRead()
  {
    SheetSearchRequest request = Parse([("q", "acme invoice"), ("offset", "10000"), ("limit", "100")]);

    Assert.Equal(("acme invoice", 10000, 100), (request.Query, request.Offset, request.Limit));
  }

  [Fact]
  public void TryParse_NoPages_Asks20MatchingPagesPerHit()
  {
    Assert.Equal(20, Parse([]).MatchingPages);
  }

  [Theory]
  [InlineData("0", 0)]
  [InlineData("1", 1)]
  [InlineData("1000", 1000)]
  public void TryParse_Pages_IsRead(string value, int expected)
  {
    Assert.Equal(expected, Parse([("pages", value)]).MatchingPages);
  }

  [Fact]
  public void MaxMatchingPages_Always_FitsTheIndexInnerResultWindow()
  {
    Assert.Equal(Infrastructure.Search.OpenSearch.OpenSearchMapping.MaxInnerResultWindow, SearchRequestParser.MaxMatchingPages);
  }

  [Fact]
  public void TryParse_RepeatedListParameters_KeepEveryValueInOrder()
  {
    SheetSearchFilters filters = Parse(
    [
      ("documentNumber", "10423"),
      ("documentNumber", "9223372036854775807"),
      ("contentType", "application/pdf"),
      ("contentType", "image/png"),
      ("uploadedBy", "alice"),
      ("uploadedBy", "bob"),
      ("fileMeta", "synthetic=true"),
      ("fileMeta", "dept=a=b"),
    ]).Filters;

    Assert.Equal([10423L, long.MaxValue], filters.DocumentNumbers);
    Assert.Equal(["application/pdf", "image/png"], filters.ContentTypes);
    Assert.Equal(["alice", "bob"], filters.UploadedBy);
    Assert.Equal([new MetadataEntry("synthetic", "true"), new MetadataEntry("dept", "a=b")], filters.FileMeta);
  }

  [Fact]
  public void TryParse_WordAndDateParameters_AreRead()
  {
    SheetSearchFilters filters = Parse(
    [
      ("fileName", "invoice 2024"),
      ("author", "doe"),
      ("createdFrom", "2024-01-01"),
      ("createdTo", "2024-01-31"),
      ("uploadedFrom", "2026-12-20"),
      ("uploadedTo", "2026-12-20"),
    ]).Filters;

    Assert.Equal("invoice 2024", filters.FileName);
    Assert.Equal("doe", filters.Author);
    Assert.Equal(new DateOnly(2024, 1, 1), filters.CreatedFrom);
    Assert.Equal(new DateOnly(2024, 1, 31), filters.CreatedTo);
    Assert.Equal(new DateOnly(2026, 12, 20), filters.UploadedFrom);
    Assert.Equal(new DateOnly(2026, 12, 20), filters.UploadedTo);
  }

  [Theory]
  [InlineData("createdFrom")]
  [InlineData("createdTo")]
  [InlineData("uploadedFrom")]
  [InlineData("uploadedTo")]
  public void TryParse_OnlyOneSideOfARange_IsAllowed(string name)
  {
    Assert.True(SearchRequestParser.TryParse(Query([(name, "2024-02-29")]), out SheetSearchRequest? _, out string? _));
  }

  [Theory]
  [InlineData("contentType")]
  [InlineData("fileName")]
  [InlineData("createdFrom")]
  [InlineData("offset")]
  public void TryParse_BlankValue_CountsAsNotGiven(string name)
  {
    SheetSearchRequest request = Parse([(name, " ")]);

    Assert.Empty(request.Filters.ContentTypes);
    Assert.Null(request.Filters.FileName);
    Assert.Null(request.Filters.CreatedFrom);
    Assert.Equal(0, request.Offset);
  }

  [Fact]
  public void TryParse_UnknownParameter_IsIgnored()
  {
    Assert.Equal("x", Parse([("q", "x"), ("order", "id desc")]).Query);
  }

  [Theory]
  [InlineData("relevance", SearchSort.Relevance)]
  [InlineData("uploaded_desc", SearchSort.UploadedNewest)]
  [InlineData("uploaded_asc", SearchSort.UploadedOldest)]
  [InlineData("doc_number_asc", SearchSort.DocumentNumberAscending)]
  [InlineData("doc_number_desc", SearchSort.DocumentNumberDescending)]
  [InlineData("title_asc", SearchSort.TitleAscending)]
  [InlineData("title_desc", SearchSort.TitleDescending)]
  [InlineData("author_asc", SearchSort.AuthorAscending)]
  [InlineData("author_desc", SearchSort.AuthorDescending)]
  [InlineData("pages_asc", SearchSort.PagesAscending)]
  [InlineData("pages_desc", SearchSort.PagesDescending)]
  [InlineData("file_type_asc", SearchSort.FileTypeAscending)]
  [InlineData("file_type_desc", SearchSort.FileTypeDescending)]
  [InlineData("TITLE_ASC", SearchSort.TitleAscending)]
  public void TryParse_Sort_IsRead(string value, SearchSort expected)
  {
    Assert.Equal(expected, Parse([("sort", value)]).Sort);
  }

  [Fact]
  public void TryParse_NoSort_IsRelevance()
  {
    Assert.Equal(SearchSort.Relevance, Parse([]).Sort);
  }

  [Theory]
  [InlineData("id desc")]
  [InlineData("newest")]
  [InlineData("doc_number")]
  public void TryParse_UnknownSort_ReturnsTheSortError(string value)
  {
    Assert.False(SearchRequestParser.TryParse(Query([("sort", value)]), out SheetSearchRequest? _, out string? errorMessage));
    Assert.Equal(SearchRequestParser.SortError, errorMessage);
  }

  [Theory]
  [InlineData("offset", "-1")]
  [InlineData("offset", "10001")]
  [InlineData("offset", "1.5")]
  [InlineData("limit", "0")]
  [InlineData("limit", "101")]
  [InlineData("limit", "abc")]
  [InlineData("pages", "-1")]
  [InlineData("pages", "1001")]
  [InlineData("pages", "many")]
  [InlineData("pages", "2.5")]
  [InlineData("documentNumber", "0")]
  [InlineData("documentNumber", "-3")]
  [InlineData("documentNumber", "12a")]
  [InlineData("documentNumber", "9223372036854775808")]
  [InlineData("createdFrom", "2026-13-01")]
  [InlineData("createdTo", "2026-02-30")]
  [InlineData("uploadedFrom", "20.12.2026")]
  [InlineData("uploadedTo", "2026-12-20T00:00:00Z")]
  [InlineData("fileMeta", "no-equals")]
  [InlineData("fileMeta", "Bad Key=v")]
  [InlineData("fileMeta", "=v")]
  public void TryParse_BadValue_ReturnsAnErrorNamingTheParameter(string name, string value)
  {
    AssertInvalid([(name, value)], name);
  }

  [Theory]
  [InlineData("createdFrom", "createdTo")]
  [InlineData("uploadedFrom", "uploadedTo")]
  public void TryParse_FromAfterTo_ReturnsAnError(string fromName, string toName)
  {
    AssertInvalid([(fromName, "2024-02-02"), (toName, "2024-02-01")], fromName);
  }

  [Theory]
  [InlineData("documentNumber", "1")]
  [InlineData("contentType", "application/pdf")]
  [InlineData("uploadedBy", "alice")]
  [InlineData("fileMeta", "k=v")]
  [InlineData("documentType", "none")]
  [InlineData("tag", "0198a3b4-0000-7000-8000-000000000001")]
  public void TryParse_MoreThan20Values_ReturnsAnError(string name, string value)
  {
    AssertInvalid(Enumerable.Repeat((name, value), 21).ToArray(), name);
  }

  [Theory]
  [InlineData("documentNumber", "1")]
  [InlineData("contentType", "application/pdf")]
  [InlineData("tag", "0198a3b4-0000-7000-8000-000000000001")]
  public void TryParse_Exactly20Values_IsAllowed(string name, string value)
  {
    Assert.True(SearchRequestParser.TryParse(Query(Enumerable.Repeat((name, value), 20).ToArray()), out SheetSearchRequest? _, out string? _));
  }

  [Theory]
  [InlineData("contentType")]
  [InlineData("uploadedBy")]
  [InlineData("fileName")]
  [InlineData("author")]
  public void TryParse_ValueOver200Characters_ReturnsAnError(string name)
  {
    AssertInvalid([(name, new string('a', 201))], name);
  }

  [Fact]
  public void TryParse_FileMetaValueOver200Characters_ReturnsAnError()
  {
    AssertInvalid([("fileMeta", "k=" + new string('a', 199))], "fileMeta");
  }

  [Fact]
  public void TryParse_Value200Characters_IsAllowed()
  {
    Assert.Equal(new string('a', 200), Parse([("author", new string('a', 200))]).Filters.Author);
  }

  [Fact]
  public void TryParse_AuthorName_ExactNamesUpToTheLongestStoredAuthor()
  {
    string longest = new('a', SearchRequestParser.MaxAuthorNameLength);

    Assert.Equal(["Alex Morgan", longest], Parse([("authorName", "Alex Morgan"), ("authorName", longest)]).Filters.AuthorNames);
    AssertInvalid([("authorName", longest + "a")], "authorName");
    AssertInvalid(Enumerable.Repeat(("authorName", "x"), 21).ToArray(), "authorName");
  }

  [Fact]
  public void TryParse_QueryOver500Characters_ReturnsAnError()
  {
    AssertInvalid([("q", new string('a', 501))], "q");
  }

  [Fact]
  public void TryParse_Query64Words_IsAllowed()
  {
    string q = string.Join(" OR ", Enumerable.Repeat("a", 32)) + " b";

    Assert.Equal(q, Parse([("q", q)]).Query);
  }

  [Fact]
  public void TryParse_QueryOver64Words_ReturnsAnError()
  {
    string q = string.Join("  ", Enumerable.Repeat("a", 65));

    Assert.False(SearchRequestParser.TryParse(Query([("q", q)]), out _, out string? error));
    Assert.Equal("q can have at most 64 words.", error);
  }

  [Theory]
  [InlineData("q")]
  [InlineData("fileName")]
  [InlineData("createdFrom")]
  public void TryParse_SingleParameterGivenTwice_ReturnsAnError(string name)
  {
    AssertInvalid([(name, "2024-01-01"), (name, "2024-01-02")], name);
  }

  // WORK-1
  [Fact]
  public void TryParse_StatusCategoryAndAssignee_ReachTheFilters()
  {
    Guid status = Guid.NewGuid();
    Guid person = Guid.NewGuid();

    SheetSearchFilters filters = Parse([("status", status.ToString()), ("status", "none"), ("statusCategory", "done"), ("statusCategory", "canceled"), ("assignedTo", "NONE"), ("assignedTo", person.ToString())]).Filters;

    Assert.Equal([status], filters.StatusIds);
    Assert.Equal([StatusCategory.Done, StatusCategory.Canceled], filters.StatusCategories);
    Assert.Equal([person], filters.AssignedToIds);
    Assert.True(filters.IncludeNoStatus);
    Assert.True(filters.IncludeUnassigned);
  }

  [Fact]
  public void TryParse_DateChoicesAndRanges_ReachTheFilters()
  {
    SheetSearchFilters filters = Parse([("due", "overdue"), ("expiresFrom", "2026-12-01"), ("expiresTo", "2026-12-31"), ("documentDate", "last_month")]).Filters;

    Assert.Equal(new DayFilter(DayChoice.Overdue), filters.Due);
    Assert.Equal(new DayFilter(null, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), filters.Expires);
    Assert.Equal(new DayFilter(DayChoice.LastMonth), filters.DocumentDate);
    Assert.True(Parse([]).Filters.Due.IsAny);
  }

  [Theory]
  [InlineData("status", "paid", "status")]
  [InlineData("statusCategory", "closed", "statusCategory")]
  [InlineData("assignedTo", "me", "assignedTo")]
  [InlineData("due", "expired", "due must be one of overdue, today, next7, next30, none.")]
  [InlineData("expires", "overdue", "expires")]
  [InlineData("documentDate", "today", "documentDate")]
  [InlineData("dueFrom", "tomorrow", "dueFrom")]
  public void TryParse_BadWorkValue_ReturnsAnErrorNamingIt(string name, string value, string expected) => AssertInvalid([(name, value)], expected);

  [Fact]
  public void TryParse_DateChoiceWithARangeOrRangeBackwards_ReturnsAnError()
  {
    AssertInvalid([("due", "today"), ("dueTo", "2026-12-31")], "due can't be combined");
    AssertInvalid([("dueFrom", "2026-12-31"), ("dueTo", "2026-12-01")], "dueFrom");
  }

  [Theory]
  [InlineData("due_asc", SearchSort.DueAscending)]
  [InlineData("due_desc", SearchSort.DueDescending)]
  [InlineData("document_date_asc", SearchSort.DocumentDateAscending)]
  [InlineData("document_date_desc", SearchSort.DocumentDateDescending)]
  public void TryParse_WorkSort_IsAccepted(string value, SearchSort expected) => Assert.Equal(expected, Parse([("sort", value)]).Sort);

  [Fact]
  public void TryParse_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SearchRequestParser.TryParse(null!, out _, out _)); // null! tests the guard.
  }

  // SEARCH-23
  [Fact]
  public void TryParse_ExcludeParameters_ReachTheExclusionsBesideThePickedValues()
  {
    Guid[] ids = Enumerable.Range(0, 8).Select(_ => Guid.NewGuid()).ToArray();

    SheetSearchFilters filters = Parse(
    [
      ("tag", ids[0].ToString()), ("excludeTag", ids[1].ToString()), ("excludeTag", "NONE"),
      ("documentType", ids[2].ToString()), ("excludeDocumentType", ids[3].ToString()), ("excludeDocumentType", "none"),
      ("status", ids[4].ToString()), ("excludeStatus", ids[5].ToString()), ("excludeStatus", "None"),
      ("assignedTo", ids[6].ToString()), ("excludeAssignedTo", ids[7].ToString()), ("excludeAssignedTo", "none"),
      ("statusCategory", "new"), ("excludeStatusCategory", "Done"),
      ("contentType", "image/png"), ("excludeContentType", "application/pdf"),
      ("uploadedBy", "p-1"), ("excludeUploadedBy", "p-2"),
      ("authorName", "Alex Morgan"), ("excludeAuthorName", "Jo Lee"),
    ]).Filters;

    Assert.Equal([ids[0]], filters.TagIds);
    Assert.False(filters.IncludeUntagged);
    Assert.Equal([ids[2]], filters.DocumentTypeIds);
    Assert.False(filters.IncludeUntyped);
    Assert.Equal([ids[4]], filters.StatusIds);
    Assert.Equal([ids[6]], filters.AssignedToIds);
    Assert.Equal([StatusCategory.New], filters.StatusCategories);
    Assert.Equal(["image/png"], filters.ContentTypes);
    Assert.Equal(["p-1"], filters.UploadedBy);
    Assert.Equal(["Alex Morgan"], filters.AuthorNames);
    SheetSearchExclusions excluded = filters.Excluded;
    Assert.Equal([ids[1]], excluded.TagIds);
    Assert.Equal([ids[3]], excluded.DocumentTypeIds);
    Assert.Equal([ids[5]], excluded.StatusIds);
    Assert.Equal([ids[7]], excluded.AssignedToIds);
    Assert.Equal((true, true, true, true), (excluded.Untagged, excluded.Untyped, excluded.NoStatus, excluded.Unassigned));
    Assert.Equal([StatusCategory.Done], excluded.StatusCategories);
    Assert.Equal(["application/pdf"], excluded.ContentTypes);
    Assert.Equal(["p-2"], excluded.UploadedBy);
    Assert.Equal(["Jo Lee"], excluded.AuthorNames);
  }

  [Theory]
  [InlineData("excludeTag")]
  [InlineData("excludeDocumentType")]
  [InlineData("excludeStatus")]
  [InlineData("excludeAssignedTo")]
  [InlineData("excludeStatusCategory")]
  [InlineData("excludeContentType")]
  [InlineData("excludeUploadedBy")]
  [InlineData("excludeAuthorName")]
  public void TryParse_ExcludeParameterAlone_PicksNothing(string name)
  {
    SheetSearchFilters filters = Parse([(name, name == "excludeStatusCategory" ? "done" : Guid.NewGuid().ToString())]).Filters;

    Assert.NotEqual(SheetSearchExclusions.None, filters.Excluded);
    Assert.Empty(filters.TagIds);
    Assert.Empty(filters.DocumentTypeIds);
    Assert.Empty(filters.StatusIds);
    Assert.Empty(filters.StatusCategories);
    Assert.Empty(filters.AssignedToIds);
    Assert.Empty(filters.ContentTypes);
    Assert.Empty(filters.UploadedBy);
    Assert.Empty(filters.AuthorNames);
  }

  [Theory]
  [InlineData("excludeTag", "finance", "excludeTag values must be ids or 'none'.")]
  [InlineData("tag", "finance", "tag values must be ids or 'none'.")]
  [InlineData("excludeDocumentType", "contract", "excludeDocumentType values must be ids or 'none'.")]
  [InlineData("excludeStatus", "paid", "excludeStatus values must be ids or 'none'.")]
  [InlineData("excludeAssignedTo", "me", "excludeAssignedTo values must be ids or 'none'.")]
  [InlineData("excludeStatusCategory", "closed", SearchRequestParser.ExcludeStatusCategoryError)]
  [InlineData("tagMode", "some", SearchRequestParser.TagModeError)]
  public void TryParse_BadExcludeValueOrTagMode_ReturnsItsError(string name, string value, string expected) => AssertInvalid([(name, value)], expected);

  [Theory]
  [InlineData("excludeTag", "none")]
  [InlineData("excludeDocumentType", "none")]
  [InlineData("excludeStatus", "none")]
  [InlineData("excludeAssignedTo", "none")]
  [InlineData("excludeStatusCategory", "done")]
  [InlineData("excludeContentType", "application/pdf")]
  [InlineData("excludeUploadedBy", "p-1")]
  [InlineData("excludeAuthorName", "Alex Morgan")]
  public void TryParse_MoreThan20ExcludedValues_ReturnsAnError(string name, string value)
  {
    AssertInvalid(Enumerable.Repeat((name, value), 21).ToArray(), name + " can be given at most 20 times.");
    Parse(Enumerable.Repeat((name, value), 20).ToArray());
  }

  [Theory]
  [InlineData(null, TagMatchMode.Any)]
  [InlineData("any", TagMatchMode.Any)]
  [InlineData("ALL", TagMatchMode.All)]
  public void TryParse_TagMode_IsRead(string? value, TagMatchMode expected) =>
    Assert.Equal(expected, Parse(value is null ? [] : [("tagMode", value)]).Filters.TagMode);

  [Fact]
  public void TryParse_TagModeTwice_ReturnsAnError() => AssertInvalid([("tagMode", "any"), ("tagMode", "all")], "tagMode can be given only once.");

  [Fact]
  public void TryParse_TagNone_IncludesUntaggedButNotWithOtherTagsUnderAll()
  {
    string tag = Guid.NewGuid().ToString();

    Assert.True(Parse([("tag", "None")]).Filters.IncludeUntagged);
    Assert.True(Parse([("tag", "none"), ("tagMode", "all")]).Filters.IncludeUntagged);
    Assert.Equal(Guid.Parse(tag), Assert.Single(Parse([("tag", "none"), ("tag", tag)]).Filters.TagIds));
    AssertInvalid([("tag", "none"), ("tag", tag), ("tagMode", "all")], SearchRequestParser.NoTagsWithAllError);
  }

  private static SheetSearchRequest Parse((string Name, string Value)[] parameters)
  {
    Assert.True(SearchRequestParser.TryParse(Query(parameters), out SheetSearchRequest? request, out string? error), error);
    return request;
  }

  private static void AssertInvalid((string Name, string Value)[] parameters, string expectedName)
  {
    Assert.False(SearchRequestParser.TryParse(Query(parameters), out SheetSearchRequest? request, out string? error));
    Assert.Null(request);
    Assert.Contains(expectedName, error, StringComparison.Ordinal);
  }

  private static Dictionary<string, StringValues> Query((string Name, string Value)[] parameters) =>
    parameters
      .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
      .ToDictionary(g => g.Key, g => new StringValues(g.Select(p => p.Value).ToArray()), StringComparer.OrdinalIgnoreCase);
}