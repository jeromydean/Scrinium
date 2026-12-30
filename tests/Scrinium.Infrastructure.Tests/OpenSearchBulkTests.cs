using System.Text;
using System.Text.Json;
using Scrinium.Core.Models;
using Scrinium.Core.Search;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public class OpenSearchBulkTests
{
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

  // The action lines of a two-index body for one indexed and one deleted sheet.
  private static readonly int[] ActionLines = [0, 2, 3, 5];

  [Fact]
  public void BuildBodies_Sheet_IsIndexedRoutedByItsBundleWithItsBundlesTokens()
  {
    (Bundle bundle, SheetIndexEntry sheet) = CreateBundle();

    string? body = OnlyBody(new SearchIndexBatch([sheet], [], []));

    string[] lines = Lines(body);
    Assert.Equal(2, lines.Length);
    AssertAction(lines[0], "index", bundle.Id.Value + "!" + sheet.Sheet.Id.Value, bundle.Id.Value.ToString());
    using (JsonDocument sheetDoc = JsonDocument.Parse(lines[1]))
    {
      Assert.Equal("user_1", Assert.Single(sheetDoc.RootElement.GetProperty("access_tokens").EnumerateArray()).GetString());
    }
  }

  [Fact]
  public void BuildBodies_BundleEntry_IsIndexedUnderItsOwnIdAfterTheSheetRoutedByTheBundle()
  {
    (Bundle bundle, SheetIndexEntry sheet) = CreateBundle();

    string[] lines = Lines(OnlyBody(new SearchIndexBatch([sheet], [], []) { Bundles = BundleIndexEntry.FromSheets([sheet]) }));

    Assert.Equal(4, lines.Length);
    AssertAction(lines[2], "index", bundle.Id.Value + "!bundle", bundle.Id.Value.ToString());
    Assert.Contains("\"entry_kind\":\"bundle\"", lines[3], StringComparison.Ordinal);
  }

  [Fact]
  public void BuildBodies_BundleEntryDelete_DeletesItByItsId()
  {
    Identity bundle = Identity.FromGuid(Guid.NewGuid());

    string[] lines = Lines(OnlyBody(SearchIndexBatch.Empty with { BundleEntryDeletes = [bundle, bundle] }));

    AssertAction(Assert.Single(lines), "delete", bundle.Value + "!bundle", bundle.Value.ToString());
  }

  [Fact]
  public void BuildBodies_BundleEntryIndexedAndDeleted_ThrowsArgumentException()
  {
    (Bundle bundle, SheetIndexEntry sheet) = CreateBundle();

    Assert.Throws<ArgumentException>(() => OnlyBody(SearchIndexBatch.Empty with { Bundles = BundleIndexEntry.FromSheets([sheet]), BundleEntryDeletes = [bundle.Id] }));
  }

  [Fact]
  public void BuildBodies_Deletes_RouteEachByTheBundleItWasFiledUnderAndDropDuplicatesButLeaveBundleDeletesOut()
  {
    Identity bundle = Identity.FromGuid(Guid.NewGuid());
    Identity oldBundle = Identity.FromGuid(Guid.NewGuid());
    Identity sheet = Identity.FromGuid(Guid.NewGuid());

    string? body = OnlyBody(new SearchIndexBatch([], [new SheetDocumentKey(oldBundle, sheet), new SheetDocumentKey(oldBundle, sheet)], [bundle]));

    string[] lines = Lines(body);
    // A bundle's sheets go by _delete_by_query (OpenSearchSearchService), not by id.
    AssertAction(Assert.Single(lines), "delete", oldBundle.Value + "!" + sheet.Value, oldBundle.Value.ToString());
  }

  [Fact]
  public void BuildBodies_TwoIndexes_RepeatsEveryActionWithEachIndexName()
  {
    (Bundle bundle, SheetIndexEntry sheet) = CreateBundle();
    SheetDocumentKey gone = new(bundle.Id, Identity.FromGuid(Guid.NewGuid()));

    string? body = OnlyBody(new SearchIndexBatch([sheet], [gone], []), ["scrinium", "scrinium-20261223100000"]);

    string[] lines = Lines(body);
    Assert.Equal(6, lines.Length);
    List<string?> indexes = [.. ActionLines.Select(i => IndexOf(lines[i]))];
    Assert.Equal(["scrinium", "scrinium", "scrinium-20261223100000", "scrinium-20261223100000"], indexes);
  }

  [Fact]
  public void BuildBodies_OneIndex_LeavesTheIndexOutOfTheActions()
  {
    (_, SheetIndexEntry sheet) = CreateBundle();

    string[] lines = Lines(OnlyBody(new SearchIndexBatch([sheet], [], [])));

    Assert.Null(IndexOf(lines[0]));
  }

  [Fact]
  public void BuildBodies_NoIndexes_ThrowsArgumentException()
  {
    (_, SheetIndexEntry sheet) = CreateBundle();

    Assert.Throws<ArgumentException>(() => OnlyBody(new SearchIndexBatch([sheet], [], []), []));
  }

  private static string? IndexOf(string actionLine)
  {
    using (JsonDocument doc = JsonDocument.Parse(actionLine))
    {
      JsonElement target = doc.RootElement.EnumerateObject().First().Value;
      return target.TryGetProperty("_index", out JsonElement index) ? index.GetString() : null;
    }
  }

  [Fact]
  public void BuildBodies_EmptyBatch_ReturnsNull()
  {
    Assert.Null(OnlyBody(SearchIndexBatch.Empty));
  }

  [Fact]
  public void BuildBodies_OnlyBundleDeletes_ReturnsNull()
  {
    Assert.Null(OnlyBody(new SearchIndexBatch([], [], [Identity.FromGuid(Guid.NewGuid())])));
  }

  [Fact]
  public void BuildBodies_DocumentIndexedAndDeleted_ThrowsArgumentException()
  {
    (Bundle bundle, SheetIndexEntry sheet) = CreateBundle();

    Assert.Throws<ArgumentException>(() => OnlyBody(new SearchIndexBatch([sheet], [new SheetDocumentKey(bundle.Id, sheet.Sheet.Id)], [])));
  }

  [Fact]
  public void ThrowIfAnyItemFailed_AllSucceeded_DoesNotThrow()
  {
    OpenSearchBulk.ThrowIfAnyItemFailed("""{"errors":false,"items":[{"index":{"_id":"a","status":201}},{"index":{"_id":"b","status":200}}]}""");
  }

  [Fact]
  public void ThrowIfAnyItemFailed_DeleteOfMissingDocument_DoesNotThrow()
  {
    OpenSearchBulk.ThrowIfAnyItemFailed("""{"errors":false,"items":[{"delete":{"_id":"a","status":404,"result":"not_found"}}]}""");
  }

  [Fact]
  public void ThrowIfAnyItemFailed_ErrorsTrueInA200Response_ThrowsNamingTheFailedItem()
  {
    string response = """
      {"errors":true,"items":[
        {"index":{"_id":"ok","status":201}},
        {"index":{"_id":"b!s","status":400,"error":{"type":"strict_dynamic_mapping_exception","reason":"mapping set to strict"}}}]}
      """;

    HttpRequestException ex = Assert.Throws<HttpRequestException>(() => OpenSearchBulk.ThrowIfAnyItemFailed(response));

    Assert.Contains("1 of 2", ex.Message, StringComparison.Ordinal);
    Assert.Contains("index b!s (400): mapping set to strict", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void ThrowIfAnyItemFailed_IndexOf404_Throws()
  {
    Assert.Throws<HttpRequestException>(() => OpenSearchBulk.ThrowIfAnyItemFailed("""{"errors":true,"items":[{"index":{"_id":"a","status":404,"error":"index_not_found"}}]}"""));
  }

  [Fact]
  public void ThrowIfAnyItemFailed_ManyFailures_NamesOnlyTheFirstFew()
  {
    string response = JsonSerializer.Serialize(new { errors = true, items = Enumerable.Range(0, 8).Select(i => new { index = new { _id = "id" + i, status = 400 } }) });

    HttpRequestException ex = Assert.Throws<HttpRequestException>(() => OpenSearchBulk.ThrowIfAnyItemFailed(response));

    Assert.Contains("8 of 8", ex.Message, StringComparison.Ordinal);
    Assert.Contains("id4", ex.Message, StringComparison.Ordinal);
    Assert.DoesNotContain("id5", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void ThrowIfAnyItemFailed_NoItems_Throws()
  {
    Assert.Throws<HttpRequestException>(() => OpenSearchBulk.ThrowIfAnyItemFailed("""{"error":"bad"}"""));
  }

  [Theory]
  [InlineData(429, true)]
  [InlineData(503, false)]
  public void ThrowIfAnyItemFailed_ItemNotTakenNow_ThrowsSearchUnavailable(int status, bool overloaded)
  {
    string response = $$$"""{"errors":true,"items":[{"index":{"_id":"a","status":400,"error":"bad"}},{"index":{"_id":"b","status":{{{status}}},"error":"later"}}]}""";

    SearchUnavailableException ex = Assert.Throws<SearchUnavailableException>(() => OpenSearchBulk.ThrowIfAnyItemFailed(response));

    Assert.Equal(overloaded, ex.IsOverloaded);
  }

  [Fact]
  public void BuildBodies_OverTheLimit_SplitsBetweenActionsAndKeepsEveryLine()
  {
    SearchIndexBatch batch = new([.. Enumerable.Range(0, 5).Select(_ => CreateBundle().Sheet)], [], []);
    string whole = OnlyBody(batch) ?? string.Empty;
    int twoActions = (whole.Length / 5 * 2) + 20;

    List<string> bodies = [.. OpenSearchBulk.BuildBodies(batch, twoActions)];

    Assert.Equal([4, 4, 2], bodies.Select(b => Lines(b).Length));
    Assert.All(bodies, b => Assert.True(Encoding.UTF8.GetByteCount(b) <= twoActions));
    Assert.All(bodies, b => Assert.StartsWith("""{"index":""", b, StringComparison.Ordinal));
    Assert.Equal(whole, string.Concat(bodies));
  }

  [Fact]
  public void BuildBodies_DocumentOverTheLimit_IsSentAlone()
  {
    SearchIndexBatch batch = new([CreateBundle().Sheet, CreateBundle().Sheet], [], []);

    Assert.Equal([2, 2], OpenSearchBulk.BuildBodies(batch, 1).Select(b => Lines(b).Length));
  }

  [Fact]
  public void BuildBodies_LimitBelowOne_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => OpenSearchBulk.BuildBodies(SearchIndexBatch.Empty, 0));
  }

  // The bodies of a batch that fits in one, or null when there are none.
  private static string? OnlyBody(SearchIndexBatch batch, IReadOnlyList<string>? indexes = null) =>
    (indexes is null ? OpenSearchBulk.BuildBodies(batch) : OpenSearchBulk.BuildBodies(batch, indexes)).SingleOrDefault();

  private static string[] Lines(string? body)
  {
    Assert.NotNull(body);
    Assert.EndsWith("\n", body, StringComparison.Ordinal);
    return body.TrimEnd('\n').Split('\n');
  }

  private static void AssertAction(string line, string action, string id, string routing)
  {
    using (JsonDocument doc = JsonDocument.Parse(line))
    {
      JsonElement target = doc.RootElement.GetProperty(action);
      Assert.Equal(id, target.GetProperty("_id").GetString());
      Assert.Equal(routing, target.GetProperty("routing").GetString());
    }
  }

  private static (Bundle Bundle, SheetIndexEntry Sheet) CreateBundle()
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 7, UploadedAt, TestPrincipals.Alice);
    bundle.SetAccess(AccessEntry.ForTokens(["user_1"], AccessLevel.Manage, AclSource.Person));
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, 1024, Identity.FromGuid(Guid.NewGuid()), 0, UploadedAt, TestPrincipals.Alice);
    SourceFile file = SourceFile.CreateOriginal(sheet.SourceFileId, "blob", "a.pdf", "application/pdf", 1, new string('a', 64), 1);
    return (bundle, new SheetIndexEntry(sheet, 7, file, [], bundle.AllowedAccessTokens));
  }
}