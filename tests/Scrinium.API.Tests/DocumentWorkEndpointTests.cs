using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Endpoints;
using Scrinium.Core.Constants;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Services;

namespace Scrinium.API.Tests;

// WORK-1: the status list, a type's statuses, and a document's status, assignee and dates, one at a time and in bulk.
public sealed class DocumentWorkEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private const string AdminPath = "/api/admin/statuses";
  private const string TypesPath = "/api/admin/document-types";
  private const string BulkPath = "/api/bundles/properties";
  private static readonly DateTimeOffset CreatedAt = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

  private readonly ScriniumApiFactory _factory;

  public DocumentWorkEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task CreateChangeAndList_RecordsManager_StoresTheCategoryAndListsItForEveryone()
  {
    string name = UniqueName("Received");

    (HttpStatusCode created, JsonElement body) = await SendAsync(HttpMethod.Post, AdminPath, new StatusRequest(name, "Just in", "new"), AdminToken());
    Guid id = body.GetProperty("id").GetGuid();
    (HttpStatusCode changed, JsonElement after) = await SendAsync(HttpMethod.Patch, AdminPath + "/" + id, new StatusRequest(null, null, "in_progress"), AdminToken());
    (_, JsonElement list) = await SendAsync(HttpMethod.Get, "/api/statuses");

    Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (created, changed));
    Assert.Equal((name, "in_progress", 0, 0), (after.GetProperty("name").GetString(), after.GetProperty("category").GetString(), after.GetProperty("documents").GetInt32(), after.GetProperty("documentTypes").GetInt32()));
    JsonElement entry = list.EnumerateArray().Single(s => s.GetProperty("id").GetGuid() == id);
    Assert.Equal(("Just in", "in_progress"), (entry.GetProperty("description").GetString(), entry.GetProperty("category").GetString()));
    Assert.False(entry.TryGetProperty("documents", out _));
  }

  [Theory]
  [InlineData("", "new")]
  [InlineData("Paid", null)]
  [InlineData("Paid", "closed")]
  public async Task Create_BadNameOrCategory_Returns400(string name, string? category)
  {
    (HttpStatusCode status, _) = await SendAsync(HttpMethod.Post, AdminPath, new StatusRequest(name, null, category), AdminToken());

    Assert.Equal(HttpStatusCode.BadRequest, status);
  }

  [Fact]
  public async Task Create_WithoutMetadataManage_Returns403()
  {
    (HttpStatusCode status, _) = await SendAsync(HttpMethod.Post, AdminPath, new StatusRequest("Paid", null, "done"));

    Assert.Equal(HttpStatusCode.Forbidden, status);
  }

  [Fact]
  public async Task CreateAndRestore_HundredActiveStatuses_Return409()
  {
    // Its own database: the other tests of the class need room for their statuses.
    using (ScriniumApiFactory factory = new())
    {
      Status archived = NewStatus("Old", StatusCategory.New, factory.DevUserId);
      archived.Archive(CreatedAt);
      using (ScriniumDbContext db = factory.CreateDbContext())
      {
        db.Statuses.Add(archived);
        db.Statuses.AddRange(Enumerable.Range(0, StatusRules.MaxActive).Select(_ => NewStatus("S", StatusCategory.New, factory.DevUserId)));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
      }

      string admin = AdminToken(factory);
      (HttpStatusCode created, JsonElement problem) = await SendAsync(HttpMethod.Post, AdminPath, new StatusRequest("One more", null, "new"), admin, factory);
      (HttpStatusCode restored, _) = await SendAsync(HttpMethod.Post, AdminPath + "/" + archived.Id + "/restore", null, admin, factory);

      Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (created, restored));
      Assert.Equal(StatusRules.TooManyActiveMessage, problem.GetProperty("detail").GetString());
    }
  }

  [Fact]
  public async Task Delete_StatusOnADocumentAndAType_Returns409SayingWhereAndUnusedReturns204()
  {
    Identity used = await AddStatusAsync("Received", StatusCategory.New);
    Identity unused = await AddStatusAsync("Spare", StatusCategory.New);
    Identity type = await AddTypeAsync("Invoice", used);
    await SeedBundleAsync(AccessLevel.Write, type, used);

    (HttpStatusCode refused, JsonElement problem) = await SendAsync(HttpMethod.Delete, AdminPath + "/" + used, null, AdminToken());
    (HttpStatusCode deleted, _) = await SendAsync(HttpMethod.Delete, AdminPath + "/" + unused, null, AdminToken());

    Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.NoContent), (refused, deleted));
    Assert.Equal("Used by 1 document and 1 document type; archive it instead.", problem.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task DocumentTypes_StatusIds_AreSavedInOrderAndLeftAloneWhenNotSent()
  {
    Guid received = (await AddStatusAsync("Received", StatusCategory.New)).Value;
    Guid paid = (await AddStatusAsync("Paid", StatusCategory.Done)).Value;

    (HttpStatusCode created, JsonElement type) = await SendAsync(HttpMethod.Post, TypesPath, new DocumentTypeRequest(UniqueName("Invoice"), null, [received, paid]), AdminToken());
    string path = TypesPath + "/" + type.GetProperty("id").GetGuid();
    (_, JsonElement reordered) = await SendAsync(HttpMethod.Patch, path, new DocumentTypeRequest(null, null, [paid, received]), AdminToken());
    (_, JsonElement renamed) = await SendAsync(HttpMethod.Patch, path, new DocumentTypeRequest(null, "Bills", null), AdminToken());

    Assert.Equal(HttpStatusCode.Created, created);
    Assert.Equal([received, paid], Ids(type, "statusIds"));
    Assert.Equal([paid, received], Ids(reordered, "statusIds"));
    Assert.Equal([paid, received], Ids(renamed, "statusIds"));
  }

  [Fact]
  public async Task DocumentTypes_UnknownRepeatedOrNewlyAddedArchivedStatus_Returns400ButAKeptArchivedOneIsFine()
  {
    Guid received = (await AddStatusAsync("Received", StatusCategory.New)).Value;
    Guid old = (await AddStatusAsync("Old", StatusCategory.New)).Value;
    (_, JsonElement type) = await SendAsync(HttpMethod.Post, TypesPath, new DocumentTypeRequest(UniqueName("Invoice"), null, [old]), AdminToken());
    string path = TypesPath + "/" + type.GetProperty("id").GetGuid();
    await SendAsync(HttpMethod.Post, AdminPath + "/" + old + "/archive", null, AdminToken());

    (HttpStatusCode kept, _) = await SendAsync(HttpMethod.Patch, path, new DocumentTypeRequest(null, null, [received, old]), AdminToken());
    (HttpStatusCode unknown, _) = await SendAsync(HttpMethod.Patch, path, new DocumentTypeRequest(null, null, [Guid.NewGuid()]), AdminToken());
    (HttpStatusCode twice, _) = await SendAsync(HttpMethod.Patch, path, new DocumentTypeRequest(null, null, [received, received]), AdminToken());
    (HttpStatusCode added, _) = await SendAsync(HttpMethod.Post, TypesPath, new DocumentTypeRequest(UniqueName("Order"), null, [old]), AdminToken());

    Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest], new[] { kept, unknown, twice, added });
  }

  [Fact]
  public async Task Patch_StatusAssigneeAndDates_ReturnsThemNamedAndNullClears()
  {
    Identity received = await AddStatusAsync("Received", StatusCategory.New);
    Identity paid = await AddStatusAsync("Paid", StatusCategory.Done);
    Identity type = await AddTypeAsync("Invoice", received, paid);
    Identity bundle = await SeedBundleAsync(AccessLevel.Write, type, received);

    (HttpStatusCode status, JsonElement body) = await PatchAsync(bundle, 1, new
    {
      statusId = paid.Value,
      assignedToId = _factory.DevUserId.Value,
      documentDate = "2026-11-02",
      dueDate = "2026-12-02",
      expiresDate = "2027-11-02",
    });
    (_, JsonElement cleared) = await PatchAsync(bundle, 2, new { assignedToId = (Guid?)null, dueDate = (string?)null });
    (_, JsonElement details) = await SendAsync(HttpMethod.Get, "/api/bundles/" + bundle);

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal((paid.Value, "done"), (body.GetProperty("status").GetProperty("id").GetGuid(), body.GetProperty("status").GetProperty("category").GetString()));
    JsonElement assignee = body.GetProperty("assignedTo");
    Assert.Equal(("user", true, true), (assignee.GetProperty("kind").GetString(), assignee.GetProperty("isMe").GetBoolean(), assignee.GetProperty("mayOpen").GetBoolean()));
    Assert.Equal(("2026-11-02", "2026-12-02", "2027-11-02"), (body.GetProperty("documentDate").GetString(), body.GetProperty("dueDate").GetString(), body.GetProperty("expiresDate").GetString()));
    Assert.Equal((JsonValueKind.Null, JsonValueKind.Null, "2026-11-02"), (cleared.GetProperty("assignedTo").ValueKind, cleared.GetProperty("dueDate").ValueKind, cleared.GetProperty("documentDate").GetString()));
    Assert.Equal((paid.Value, "2027-11-02"), (details.GetProperty("status").GetProperty("id").GetGuid(), details.GetProperty("expiresDate").GetString()));
  }

  [Theory]
  [InlineData("""{"dueDate":"02/12/2026"}""")]
  [InlineData("""{"dueDate":20261202}""")]
  [InlineData("""{"statusId":"paid"}""")]
  [InlineData("""{"assignedToId":true}""")]
  [InlineData("{}")]
  public async Task Patch_MalformedWorkValue_Returns400(string json)
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);

    (HttpStatusCode status, JsonElement body) = await PatchAsync(bundle, 1, JsonSerializer.Deserialize<JsonElement>(json));

    Assert.Equal((HttpStatusCode.BadRequest, BundlePropertiesEndpoints.BadBodyDetail), (status, body.GetProperty("detail").GetString()));
  }

  [Fact]
  public async Task GetDetails_ReadOnlyCaller_IsNotToldWhetherTheAssigneeMayOpenIt()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Read, assignee: _factory.OtherUserId);

    (_, JsonElement body) = await SendAsync(HttpMethod.Get, "/api/bundles/" + bundle);

    Assert.Equal(_factory.OtherUserId.Value, body.GetProperty("assignedTo").GetProperty("id").GetGuid());
    Assert.Equal(JsonValueKind.Null, body.GetProperty("assignedTo").GetProperty("mayOpen").ValueKind);
  }

  [Fact]
  public async Task Assignees_WriteCaller_ListsUsersAndGroupsWithWhetherTheyMayOpen()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Get, "/api/bundles/" + bundle + "/assignees?limit=50");

    Assert.Equal(HttpStatusCode.OK, status);
    List<JsonElement> choices = body.EnumerateArray().ToList();
    JsonElement me = choices.Single(c => c.GetProperty("isMe").GetBoolean());
    Assert.Equal((_factory.DevUserId.Value, true), (me.GetProperty("id").GetGuid(), me.GetProperty("mayOpen").GetBoolean()));
    Assert.False(choices.Single(c => c.GetProperty("id").GetGuid() == _factory.OtherUserId.Value).GetProperty("mayOpen").GetBoolean());
    Assert.Contains(choices, c => c.GetProperty("id").GetGuid() == _factory.StaffGroupId.Value && c.GetProperty("kind").GetString() == "group");
    Assert.All(choices, c => Assert.True(c.GetProperty("kind").GetString() is "user" or "group"));
  }

  [Fact]
  public async Task Assignees_NoQueryAndCallerNotAmongTheFirstNames_ListsTheCallerFirst()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.Principals.AddRange(Enumerable.Range(0, 2).Select(i =>
        Principal.Create(Identity.FromGuid(Guid.NewGuid()), PrincipalKind.User, TestTokens.Issuer, Guid.NewGuid().ToString(), "!AAA " + i, null, CreatedAt)));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    (_, JsonElement all) = await SendAsync(HttpMethod.Get, "/api/bundles/" + bundle + "/assignees?limit=2");
    (_, JsonElement searched) = await SendAsync(HttpMethod.Get, "/api/bundles/" + bundle + "/assignees?limit=2&query=%21AAA");

    Assert.Equal([true, false], all.EnumerateArray().Select(c => c.GetProperty("isMe").GetBoolean()));
    Assert.StartsWith("!AAA", all[1].GetProperty("displayName").GetString(), StringComparison.Ordinal);
    Assert.All(searched.EnumerateArray(), c => Assert.False(c.GetProperty("isMe").GetBoolean()));
  }

  [Fact]
  public async Task Assignees_ReadOnlyHiddenOrBadLimit_Returns403404And400()
  {
    Identity readOnly = await SeedBundleAsync(AccessLevel.Read);
    Identity hidden = await SeedBundleAsync(null);

    (HttpStatusCode forbidden, _) = await SendAsync(HttpMethod.Get, "/api/bundles/" + readOnly + "/assignees");
    (HttpStatusCode notFound, _) = await SendAsync(HttpMethod.Get, "/api/bundles/" + hidden + "/assignees");
    (HttpStatusCode badLimit, _) = await SendAsync(HttpMethod.Get, "/api/bundles/" + readOnly + "/assignees?limit=51");

    Assert.Equal([HttpStatusCode.Forbidden, HttpStatusCode.NotFound, HttpStatusCode.BadRequest], new[] { forbidden, notFound, badLimit });
  }

  [Fact]
  public async Task Bulk_StatusNotEveryTypeUses_ReportsPerDocumentWithTheValuesToPutBack()
  {
    Identity received = await AddStatusAsync("Received", StatusCategory.New);
    Identity paid = await AddStatusAsync("Paid", StatusCategory.Done);
    Identity invoice = await AddTypeAsync("Invoice", received, paid);
    Identity changed = await SeedBundleAsync(AccessLevel.Write, invoice, received);
    Identity same = await SeedBundleAsync(AccessLevel.Write, invoice, paid);
    Identity untyped = await SeedBundleAsync(AccessLevel.Write);
    Identity hidden = await SeedBundleAsync(null);

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Post, BulkPath, new { bundleIds = new[] { changed.Value, same.Value, untyped.Value, hidden.Value }, statusId = paid.Value });

    Assert.Equal(HttpStatusCode.OK, status);
    List<JsonElement> results = body.GetProperty("results").EnumerateArray().ToList();
    Assert.Equal([BulkOutcomes.Changed, BulkOutcomes.Unchanged, BulkOutcomes.Forbidden, BulkOutcomes.NotFound], results.Select(r => r.GetProperty("outcome").GetString()));
    Assert.Equal(received.ToString(), results[0].GetProperty("previous").GetProperty("statusId").GetString());
    Assert.Equal(BundlePropertiesService.BadStatusMessage, results[2].GetProperty("reason").GetString());
    Assert.Equal(paid, (await StoredAsync(changed)).StatusId);
  }

  [Fact]
  public async Task Bulk_AssigneeAndDueDate_CountsWhoMayNotOpenAndPreviousPutsBack()
  {
    Identity first = await SeedBundleAsync(AccessLevel.Write);
    Identity second = await SeedBundleAsync(AccessLevel.Write);
    Guid[] ids = [first.Value, second.Value];

    (_, JsonElement other) = await SendAsync(HttpMethod.Post, BulkPath, new { bundleIds = ids, assignedToId = _factory.OtherUserId.Value, dueDate = "2026-12-31" });
    (_, JsonElement mine) = await SendAsync(HttpMethod.Post, BulkPath, new { bundleIds = ids, assignedToId = _factory.DevUserId.Value });
    JsonElement previous = other.GetProperty("results")[0].GetProperty("previous");
    (_, JsonElement undone) = await SendAsync(HttpMethod.Post, BulkPath, new { bundleIds = ids, assignedToId = previous.GetProperty("assignedToId").GetString(), dueDate = previous.GetProperty("dueDate").GetString() });

    Assert.Equal((2, 0), (other.GetProperty("mayNotOpen").GetInt32(), mine.GetProperty("mayNotOpen").GetInt32()));
    Assert.All(undone.GetProperty("results").EnumerateArray(), r => Assert.Equal(BulkOutcomes.Changed, r.GetProperty("outcome").GetString()));
    Bundle stored = await StoredAsync(first);
    Assert.Equal(((Identity?)null, (DateOnly?)null), (stored.AssignedToId, stored.DueDate));
  }

  [Fact]
  public async Task Bulk_TypeAndStatusTogether_RestoresATypeChange()
  {
    Identity received = await AddStatusAsync("Received", StatusCategory.New);
    Identity paid = await AddStatusAsync("Paid", StatusCategory.Done);
    Identity invoice = await AddTypeAsync("Invoice", received, paid);
    Identity letter = await AddTypeAsync("Letter");
    Identity bundle = await SeedBundleAsync(AccessLevel.Write, invoice, paid);

    (_, JsonElement set) = await SendAsync(HttpMethod.Post, "/api/bundles/document-type", new BulkDocumentTypeRequest([bundle.Value], letter.Value));
    JsonElement result = set.GetProperty("results")[0];
    await SendAsync(HttpMethod.Post, BulkPath, new
    {
      bundleIds = new[] { bundle.Value },
      documentTypeId = result.GetProperty("previousDocumentTypeId").GetGuid(),
      statusId = result.GetProperty("previousStatusId").GetGuid(),
    });

    Bundle stored = await StoredAsync(bundle);
    Assert.Equal(((Identity?)invoice, (Identity?)paid), (stored.DocumentTypeId, stored.StatusId));
  }

  [Fact]
  public async Task Bulk_NothingToSetATitleNoDocumentsOrUnknownValues_Returns400()
  {
    Guid[] ids = [(await SeedBundleAsync(AccessLevel.Write)).Value];
    object[] bodies =
    [
      new { bundleIds = ids },
      new { bundleIds = ids, title = "Same" },
      new { bundleIds = Array.Empty<Guid>(), dueDate = "2026-12-31" },
      new { dueDate = "2026-12-31" },
      new { bundleIds = new[] { "x" }, dueDate = "2026-12-31" },
      new { bundleIds = ids, dueDate = "31.12.2026" },
      new { bundleIds = ids, statusId = Guid.NewGuid() },
      new { bundleIds = ids, assignedToId = Guid.NewGuid() },
      new { bundleIds = ids, documentTypeId = Guid.NewGuid() },
    ];

    foreach (object body in bodies)
    {
      (HttpStatusCode status, _) = await SendAsync(HttpMethod.Post, BulkPath, body);
      Assert.Equal(HttpStatusCode.BadRequest, status);
    }
  }

  private static string UniqueName(string prefix) => prefix + " " + Guid.NewGuid().ToString("N")[..8];

  private static List<Guid> Ids(JsonElement element, string name) => element.GetProperty(name).EnumerateArray().Select(e => e.GetGuid()).ToList();

  private static Status NewStatus(string name, StatusCategory category, Identity by) => Status.Create(Identity.FromGuid(Guid.NewGuid()), UniqueName(name), category, null, CreatedAt, by);

  private string AdminToken(ScriniumApiFactory? factory = null) =>
    TestTokens.Create((factory ?? _factory).SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "admin", [TestTokens.AdminsGroupId]));

  private async Task<Identity> AddStatusAsync(string name, StatusCategory category)
  {
    Status status = NewStatus(name, category, _factory.DevUserId);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.Statuses.Add(status);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return status.Id;
  }

  private async Task<Identity> AddTypeAsync(string name, params Identity[] statuses)
  {
    DocumentType type = DocumentType.Create(Identity.FromGuid(Guid.NewGuid()), UniqueName(name), null, CreatedAt, _factory.DevUserId);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.DocumentTypes.Add(type);
      db.DocumentTypeStatuses.AddRange(statuses.Select((id, i) => DocumentTypeStatus.Create(type.Id, id, i)));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return type.Id;
  }

  private async Task<Identity> SeedBundleAsync(AccessLevel? level, Identity? type = null, Identity? status = null, Identity? assignee = null)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), await _factory.DocumentNumbers.NextAsync(TestContext.Current.CancellationToken), CreatedAt, _factory.DevUserId);
    bundle.SetDocumentType(type, status);
    if (assignee is not null)
    {
      bundle.ChangeProperties(BundlePropertiesChange.OfAssignedTo(assignee), CreatedAt, _factory.DevUserId);
    }

    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.Bundles.Add(bundle);
      db.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle.Id, level is null ? "user_someone-else" : _factory.DevUserToken, level ?? AccessLevel.Manage, AclSource.Person, DateTimeOffset.UnixEpoch, null));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return bundle.Id;
  }

  private async Task<Bundle> StoredAsync(Identity id)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      return await db.Bundles.AsNoTracking().SingleAsync(b => b.Id == id, TestContext.Current.CancellationToken);
    }
  }

  private Task<(HttpStatusCode Status, JsonElement Body)> PatchAsync(Identity bundle, long version, object body) =>
    SendAsync(HttpMethod.Patch, "/api/bundles/" + bundle + "/properties", body, ifMatch: "\"" + version + "\"");

  private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpMethod method, string path, object? body = null, string? token = null, ScriniumApiFactory? factory = null, string? ifMatch = null)
  {
    using (HttpRequestMessage request = new(method, path))
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims()));
      if (ifMatch is not null)
      {
        request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
      }

      if (body is not null)
      {
        request.Content = JsonContent.Create(body);
      }

      HttpResponseMessage response = await (factory ?? _factory).CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
      string text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
      Assert.True(response.StatusCode != HttpStatusCode.InternalServerError, text);
      using (JsonDocument answer = JsonDocument.Parse(text.Length == 0 ? "{}" : text))
      {
        return (response.StatusCode, answer.RootElement.Clone());
      }
    }
  }
}