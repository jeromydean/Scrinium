using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Endpoints;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.API.Tests;

// API-2: GET /api/uploads, GET /api/uploads/{jobId}, POST /api/uploads/{jobId}/retry and GET
// /api/status/index. Each test signs in as users of its own (a fresh subject and group, plus the
// contributors group so they may upload). An upload grants only its uploader and the default group
// (staff), which these users aren't in, so the jobs other tests leave behind never show up in their lists.
public sealed class UploadEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private const string Worker = "test-worker";
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(10);

  private readonly ScriniumApiFactory _factory;
  private readonly string _group = Guid.NewGuid().ToString();

  public UploadEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task List_OwnUploads_Returns200WithTheItemsTheCountsAndTheChips()
  {
    string alice = UserToken();
    Guid older = await UploadAsync(alice, "older.pdf");
    Guid newer = await UploadAsync(alice, "newer.pdf");

    JsonElement list = await GetAsync("/api/uploads", alice, HttpStatusCode.OK);

    JsonElement[] items = list.GetProperty("items").EnumerateArray().ToArray();
    Assert.Equal([newer, older], items.Select(i => i.GetProperty("jobId").GetGuid()));
    JsonElement item = items[0];
    Assert.Equal(("newer.pdf", "application/pdf", "you", "processing", "Split"), (item.GetProperty("fileName").GetString(), item.GetProperty("contentType").GetString(), item.GetProperty("uploadedBy").GetString(), item.GetProperty("state").GetString(), item.GetProperty("stage").GetString()));
    Assert.Equal(
      ["Received:done", "Split:active", "Text:pending", "Barcodes:pending", "OCR:pending", "Attach:pending", "Indexed:pending"],
      item.GetProperty("stages").EnumerateArray().Select(s => s.GetProperty("name").GetString() + ":" + s.GetProperty("state").GetString()));
    Assert.False(item.GetProperty("canRetry").GetBoolean());
    Assert.False(item.GetProperty("converted").GetBoolean());
    Assert.Equal(JsonValueKind.Null, item.GetProperty("progress").ValueKind);
    Assert.Equal(JsonValueKind.Null, list.GetProperty("nextCursor").ValueKind);
    JsonElement counts = list.GetProperty("counts");
    Assert.Equal((2, 2, 0, 2), (counts.GetProperty("all").GetInt32(), counts.GetProperty("inProgress").GetInt32(), counts.GetProperty("failed").GetInt32(), counts.GetProperty("mine").GetInt32()));
  }

  [Fact]
  public async Task List_UploadSharedByAnotherUser_SaysSomeoneElseAndIsNotMine()
  {
    string alice = UserToken();
    string bob = UserToken();
    Guid jobId = await UploadAsync(alice, "shared.pdf");
    await GrantGroupAsync(jobId, _group);

    JsonElement list = await GetAsync("/api/uploads", bob, HttpStatusCode.OK);

    Assert.Equal("someone_else", Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("uploadedBy").GetString());
    Assert.Equal(0, list.GetProperty("counts").GetProperty("mine").GetInt32());
  }

  [Fact]
  public async Task List_LimitOne_PagesThroughWithTheCursor()
  {
    string alice = UserToken();
    Guid older = await UploadAsync(alice, "older.pdf");
    Guid newer = await UploadAsync(alice, "newer.pdf");

    JsonElement first = await GetAsync("/api/uploads?limit=1", alice, HttpStatusCode.OK);
    string cursor = first.GetProperty("nextCursor").GetString() ?? throw new InvalidOperationException("No cursor.");
    JsonElement second = await GetAsync("/api/uploads?limit=1&after=" + Uri.EscapeDataString(cursor), alice, HttpStatusCode.OK);

    Assert.Equal(newer, Assert.Single(first.GetProperty("items").EnumerateArray()).GetProperty("jobId").GetGuid());
    Assert.Equal(older, Assert.Single(second.GetProperty("items").EnumerateArray()).GetProperty("jobId").GetGuid());
    Assert.Equal(JsonValueKind.Null, second.GetProperty("nextCursor").ValueKind);
  }

  [Fact]
  public async Task List_FailedFilter_ShowsOnlyTheFailedUploadWithItsReasonAndRetry()
  {
    string alice = UserToken();
    await UploadAsync(alice, "fine.pdf");
    Guid broken = await UploadAsync(alice, "broken.pdf");
    await FailAsync(broken, "Damaged PDF.");

    JsonElement list = await GetAsync("/api/uploads?filter=failed", alice, HttpStatusCode.OK);

    JsonElement item = Assert.Single(list.GetProperty("items").EnumerateArray());
    Assert.Equal((broken, "failed", "Damaged PDF.", "Split", true), (item.GetProperty("jobId").GetGuid(), item.GetProperty("state").GetString(), item.GetProperty("error").GetString(), item.GetProperty("stage").GetString(), item.GetProperty("canRetry").GetBoolean()));
    Assert.Contains(item.GetProperty("stages").EnumerateArray(), s => s.GetProperty("name").GetString() == "Split" && s.GetProperty("state").GetString() == "failed");
  }

  [Theory]
  [InlineData("/api/uploads?filter=everything", UploadEndpoints.BadFilterDetail)]
  [InlineData("/api/uploads?limit=0", UploadEndpoints.BadLimitDetail)]
  [InlineData("/api/uploads?limit=101", UploadEndpoints.BadLimitDetail)]
  [InlineData("/api/uploads?after=nonsense", UploadEndpoints.BadCursorDetail)]
  public async Task List_BadParameters_Returns400(string path, string detail)
  {
    JsonElement problem = await GetAsync(path, UserToken(), HttpStatusCode.BadRequest);

    Assert.Equal(detail, problem.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task Get_VisibleUpload_ReturnsItAndItsTimeline()
  {
    string alice = UserToken();
    Guid jobId = await UploadAsync(alice, "a.pdf");
    await FailAsync(jobId, "Damaged PDF.");

    JsonElement details = await GetAsync("/api/uploads/" + jobId, alice, HttpStatusCode.OK);

    Assert.Equal(jobId, details.GetProperty("upload").GetProperty("jobId").GetGuid());
    Assert.Equal(
      ["received::", "failed:Split:Damaged PDF."],
      details.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("kind").GetString() + ":" + e.GetProperty("stage").GetString() + ":" + e.GetProperty("detail").GetString()));
  }

  [Fact]
  public async Task Get_HiddenUpload_Returns404()
  {
    Guid jobId = await UploadAsync(UserToken(), "a.pdf");

    await GetAsync("/api/uploads/" + jobId, UserToken(group: Guid.NewGuid().ToString()), HttpStatusCode.NotFound);
  }

  [Fact]
  public async Task Retry_OwnFailedUpload_Returns202AndProcessesAgain()
  {
    string alice = UserToken();
    Guid jobId = await UploadAsync(alice, "a.pdf");
    await FailAsync(jobId, "Damaged PDF.");

    JsonElement item = await PostAsync("/api/uploads/" + jobId + "/retry", alice, HttpStatusCode.Accepted);

    Assert.Equal(("processing", "Split", false), (item.GetProperty("state").GetString(), item.GetProperty("stage").GetString(), item.GetProperty("canRetry").GetBoolean()));
    Assert.Equal(JsonValueKind.Null, item.GetProperty("error").ValueKind);
  }

  [Fact]
  public async Task Retry_SomeoneElsesUpload_Returns403()
  {
    string alice = UserToken();
    Guid jobId = await UploadAsync(alice, "a.pdf");
    await FailAsync(jobId, "Damaged PDF.");
    await GrantGroupAsync(jobId, _group);

    JsonElement problem = await PostAsync("/api/uploads/" + jobId + "/retry", UserToken(), HttpStatusCode.Forbidden);

    Assert.Equal(UploadEndpoints.NotUploaderDetail, problem.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task Retry_UploadStillProcessing_Returns409()
  {
    string alice = UserToken();
    Guid jobId = await UploadAsync(alice, "a.pdf");

    JsonElement problem = await PostAsync("/api/uploads/" + jobId + "/retry", alice, HttpStatusCode.Conflict);

    Assert.Equal(UploadEndpoints.NotFailedDetail, problem.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task Retry_UnknownUpload_Returns404()
  {
    await PostAsync("/api/uploads/" + Guid.NewGuid() + "/retry", UserToken(), HttpStatusCode.NotFound);
  }

  [Theory]
  [InlineData("GET", "/api/uploads")]
  [InlineData("GET", "/api/status/index")]
  [InlineData("POST", "/api/uploads/00000000-0000-0000-0000-000000000001/retry")]
  public async Task Endpoints_NoToken_Return401(string method, string path)
  {
    using (HttpRequestMessage request = new(new HttpMethod(method), path))
    {
      HttpResponseMessage response = await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
      Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
  }

  [Fact]
  public async Task IndexStatus_SignedIn_Returns200WithTheBacklog()
  {
    JsonElement status = await GetAsync("/api/status/index", UserToken(), HttpStatusCode.OK);

    int pending = status.GetProperty("pendingChanges").GetInt32();
    Assert.True(pending >= 0);
    Assert.True(status.GetProperty("failedChanges").GetInt32() >= 0);
    Assert.Equal(pending == 0, status.GetProperty("upToDate").GetBoolean());
  }

  [Fact]
  public async Task List_SystemAdmin_SeesEveryonesUploadsWithoutFileNamesTheyCannotRead()
  {
    Guid jobId = await UploadAsync(UserToken(), "private.pdf");

    JsonElement list = await GetAsync("/api/uploads?limit=100", AdminToken(), HttpStatusCode.OK);

    JsonElement item = Assert.Single(list.GetProperty("items").EnumerateArray(), i => i.GetProperty("jobId").GetGuid() == jobId);
    Assert.Equal(("someone_else", JsonValueKind.Null, false, false), (item.GetProperty("uploadedBy").GetString(), item.GetProperty("fileName").ValueKind, item.GetProperty("canRead").GetBoolean(), item.GetProperty("canRetry").GetBoolean()));
  }

  [Fact]
  public async Task List_SystemAdminWhoCanReadTheBundle_SeesTheFileName()
  {
    Guid jobId = await UploadAsync(UserToken(), "shared.pdf");
    string adminGroup = Guid.NewGuid().ToString();
    string admin = AdminToken(adminGroup);
    await GetAsync("/api/uploads?limit=1", admin, HttpStatusCode.OK); // Signing in creates the group's principal.
    await GrantGroupAsync(jobId, adminGroup);

    JsonElement details = await GetAsync("/api/uploads/" + jobId, admin, HttpStatusCode.OK);

    JsonElement upload = details.GetProperty("upload");
    Assert.Equal(("shared.pdf", true), (upload.GetProperty("fileName").GetString(), upload.GetProperty("canRead").GetBoolean()));
  }

  [Fact]
  public async Task Get_SystemAdmin_SeesSomeoneElsesUploadWithItsFileNameHidden()
  {
    Guid jobId = await UploadAsync(UserToken(), "private.pdf");

    JsonElement details = await GetAsync("/api/uploads/" + jobId, AdminToken(), HttpStatusCode.OK);

    Assert.Equal(JsonValueKind.Null, details.GetProperty("upload").GetProperty("fileName").ValueKind);
    Assert.False(details.GetProperty("upload").GetProperty("canRead").GetBoolean());
  }

  [Fact]
  public async Task Retry_SystemAdminOnSomeoneElsesFailedUpload_Returns202()
  {
    Guid jobId = await UploadAsync(UserToken(), "a.pdf");
    await FailAsync(jobId, "Damaged PDF.");

    JsonElement listed = await GetAsync("/api/uploads/" + jobId, AdminToken(), HttpStatusCode.OK);
    JsonElement item = await PostAsync("/api/uploads/" + jobId + "/retry", AdminToken(), HttpStatusCode.Accepted);

    Assert.True(listed.GetProperty("upload").GetProperty("canRetry").GetBoolean());
    Assert.Equal("processing", item.GetProperty("state").GetString());
  }

  [Fact]
  public async Task List_PersonWithoutViewAll_DoesNotSeeUploadsTheyCannotRead()
  {
    Guid jobId = await UploadAsync(UserToken(), "private.pdf");

    JsonElement list = await GetAsync("/api/uploads?limit=100", UserToken(group: Guid.NewGuid().ToString()), HttpStatusCode.OK);

    Assert.DoesNotContain(list.GetProperty("items").EnumerateArray(), i => i.GetProperty("jobId").GetGuid() == jobId);
  }

  // A member of the admins group (System and Access administrator, plus Contributor).
  private string AdminToken(string? group = null)
  {
    Dictionary<string, object> claims = TestTokens.UserClaims(Guid.NewGuid().ToString(), "admin", [group ?? Guid.NewGuid().ToString(), TestTokens.AdminsGroupId]);
    return TestTokens.Create(_factory.SigningKey, claims);
  }

  private string UserToken(string? group = null)
  {
    Dictionary<string, object> claims = TestTokens.UserClaims(Guid.NewGuid().ToString(), "someone", [group ?? _group, TestTokens.ContributorsGroupId]);
    return TestTokens.Create(_factory.SigningKey, claims);
  }

  private async Task<Guid> UploadAsync(string token, string fileName)
  {
    using (MultipartFormDataContent form = new())
    {
      ByteArrayContent file = new(Encoding.ASCII.GetBytes("%PDF-1.4 synthetic test document " + Guid.NewGuid()));
      file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
      form.Add(file, "file", fileName);
      using (HttpRequestMessage request = new(HttpMethod.Post, "/api/documents/upload") { Content = form })
      {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        HttpResponseMessage response = await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
        {
          return body.RootElement.GetProperty("jobId").GetGuid();
        }
      }
    }
  }

  // Gives the provider group (whose principal the API created when a member signed in) Read on the job's bundle.
  private async Task GrantGroupAsync(Guid jobId, string providerGroupId)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Identity bundleId = (await db.IngestionJobs.SingleAsync(j => j.Id == Identity.FromGuid(jobId), TestContext.Current.CancellationToken)).BundleId;
      Principal group = await db.Principals.SingleAsync(p => p.Kind == PrincipalKind.Group && p.ExternalId == providerGroupId, TestContext.Current.CancellationToken);
      db.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundleId, PrincipalTokens.ForGroup(group.Id), AccessLevel.Manage, AclSource.Person, DateTimeOffset.UnixEpoch, null));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
  }

  // Claims jobs as the processing worker would until this one is held, then fails it with a reason.
  private async Task FailAsync(Guid jobId, string reason)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      IngestionJobRepository repository = new(db, TimeProvider.System);
      while (await repository.ClaimAsync(Worker, Lease, TestContext.Current.CancellationToken) is IngestionJob claimed)
      {
        if (claimed.Id.Value == jobId)
        {
          Assert.True(await repository.FailAsync(claimed.Id, Worker, "IngestionRejectedException: " + reason, reason, TestContext.Current.CancellationToken));
          return;
        }
      }

      Assert.Fail("The job could not be claimed.");
    }
  }

  private async Task<JsonElement> GetAsync(string path, string token, HttpStatusCode expected) =>
    await SendAsync(HttpMethod.Get, path, token, expected);

  private async Task<JsonElement> PostAsync(string path, string token, HttpStatusCode expected) =>
    await SendAsync(HttpMethod.Post, path, token, expected);

  private async Task<JsonElement> SendAsync(HttpMethod method, string path, string token, HttpStatusCode expected)
  {
    using (HttpRequestMessage request = new(method, path))
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      HttpResponseMessage response = await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
      string text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
      Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {text}");
      using (JsonDocument body = JsonDocument.Parse(text.Length == 0 ? "{}" : text))
      {
        return body.RootElement.Clone();
      }
    }
  }
}