using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Endpoints;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

// POC-3 slice 2: the Import service uploads as a machine with uploads.service. It gets no ACL entry; its
// documents get its own default group (imports), else the system default (staff), else it is refused.
public sealed class ImportServiceTests : IClassFixture<ScriniumApiFactory>
{
  private readonly ScriniumApiFactory _factory;

  public ImportServiceTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task Upload_ImportService_Returns202AndGrantsOnlyItsOwnDefaultGroup()
  {
    HttpResponseMessage response = await UploadAsync(_factory.CreateClient(), ServiceToken(ScriniumApiFactory.ServiceClientId));

    Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    (Guid _, Guid bundleId) = await ReadAcceptedAsync(response);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Principal imports = await db.Principals.SingleAsync(p => p.Kind == PrincipalKind.Group && p.ExternalId == TestTokens.ImportsGroupId, TestContext.Current.CancellationToken);
      Principal service = await db.Principals.SingleAsync(p => p.Kind == PrincipalKind.Service && p.ExternalId == ScriniumApiFactory.ServiceClientId, TestContext.Current.CancellationToken);
      Assert.Equal([PrincipalTokens.ForGroup(imports.Id)], await BundleTokensAsync(db, bundleId));
      Bundle bundle = await db.Bundles.SingleAsync(b => b.Id == Identity.FromGuid(bundleId), TestContext.Current.CancellationToken);
      Assert.Equal(service.Id, bundle.CreatedBy);
    }
  }

  [Fact]
  public async Task Upload_ServiceWithoutItsOwnDefault_GrantsTheSystemDefaultGroup()
  {
    HttpResponseMessage response = await UploadAsync(_factory.CreateClient(), ServiceToken(ScriniumApiFactory.NoDefaultServiceClientId));

    Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    (Guid _, Guid bundleId) = await ReadAcceptedAsync(response);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Assert.Equal([_factory.StaffToken], await BundleTokensAsync(db, bundleId));
    }
  }

  [Fact]
  public async Task Upload_ServiceWithNoDefaultAnywhere_Returns409AndIngestsNothing()
  {
    using (WebApplicationFactory<Program> noSystemDefault = WithoutSystemDefaultGroup())
    {
      int before = await CountJobsAsync();

      HttpResponseMessage response = await UploadAsync(noSystemDefault.CreateClient(), ServiceToken(ScriniumApiFactory.NoDefaultServiceClientId));

      Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
      using (JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
      {
        Assert.Equal(DocumentEndpoints.NoServiceDefaultDetail, problem.RootElement.GetProperty("detail").GetString());
      }

      Assert.Equal(before, await CountJobsAsync());
    }
  }

  [Fact]
  public async Task Upload_PersonWithNoSystemDefaultGroup_IsPrivateToTheUploader()
  {
    using (WebApplicationFactory<Program> noSystemDefault = WithoutSystemDefaultGroup())
    {
      HttpResponseMessage response = await UploadAsync(noSystemDefault.CreateClient(), TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims()));

      Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
      (Guid _, Guid bundleId) = await ReadAcceptedAsync(response);
      using (ScriniumDbContext db = _factory.CreateDbContext())
      {
        Assert.Equal([_factory.DevUserToken], await BundleTokensAsync(db, bundleId));
      }
    }
  }

  [Fact]
  public async Task UploadStatus_ImportServiceOwnJob_Returns200()
  {
    string token = ServiceToken(ScriniumApiFactory.ServiceClientId);
    (Guid jobId, Guid bundleId) = await ReadAcceptedAsync(await UploadAsync(_factory.CreateClient(), token));

    HttpResponseMessage response = await SendAsync("/api/documents/uploads/" + jobId, token);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    using (JsonDocument status = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
    {
      Assert.Equal((jobId, bundleId), (status.RootElement.GetProperty("jobId").GetGuid(), status.RootElement.GetProperty("bundleId").GetGuid()));
    }
  }

  [Fact]
  public async Task UploadsList_ImportService_ShowsItsOwnUploadWithoutTheFileName()
  {
    string token = ServiceToken(ScriniumApiFactory.ServiceClientId);
    (Guid jobId, Guid _) = await ReadAcceptedAsync(await UploadAsync(_factory.CreateClient(), token));
    await UploadAsync(_factory.CreateClient(), TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims()));

    HttpResponseMessage response = await SendAsync("/api/uploads?limit=100", token);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    using (JsonDocument list = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
    {
      JsonElement[] items = list.RootElement.GetProperty("items").EnumerateArray().ToArray();
      Assert.Contains(items, i => i.GetProperty("jobId").GetGuid() == jobId);
      Assert.All(items, i => Assert.Equal(("you", JsonValueKind.Null, false), (i.GetProperty("uploadedBy").GetString(), i.GetProperty("fileName").ValueKind, i.GetProperty("canRead").GetBoolean())));
    }
  }

  [Fact]
  public async Task ContentEndpoints_ImportServiceOnItsOwnBundle_Return403()
  {
    string token = ServiceToken(ScriniumApiFactory.ServiceClientId);
    (Guid _, Guid bundleId) = await ReadAcceptedAsync(await UploadAsync(_factory.CreateClient(), token));
    Guid sheetId = await SeedSheetAsync(bundleId);

    string[] paths =
    [
      "/api/search?q=invoice",
      "/api/bundles/" + bundleId,
      "/api/bundles/" + bundleId + "/sheets",
      "/api/bundles/" + bundleId + "/metadata",
      "/api/sheets/" + sheetId + "/renditions/preview",
      "/api/sheets/" + sheetId + "/text",
    ];
    foreach (string path in paths)
    {
      HttpResponseMessage response = await SendAsync(path, token);
      Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{path}: {response.StatusCode}");
    }
  }

  // Gives the bundle its first sheet, as the processing worker would after splitting the file.
  private async Task<Guid> SeedSheetAsync(Guid bundleId)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Identity bundle = Identity.FromGuid(bundleId);
      IngestionJob job = await db.IngestionJobs.SingleAsync(j => j.BundleId == bundle, TestContext.Current.CancellationToken);
      Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle, SheetPositions.First, job.SourceFileId, 0, DateTimeOffset.UtcNow, job.UploadedBy);
      db.Sheets.Add(sheet);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
      return sheet.Id.Value;
    }
  }

  private WebApplicationFactory<Program> WithoutSystemDefaultGroup() =>
    _factory.WithWebHostBuilder(b => b.UseSetting("Access:DefaultGroup:GroupId", string.Empty));

  private string ServiceToken(string clientId) => TestTokens.Create(_factory.SigningKey, TestTokens.ServiceClaims(clientId));

  private static async Task<string[]> BundleTokensAsync(ScriniumDbContext db, Guid bundleId) =>
    await db.Acls
      .Where(a => a.ResourceId == Identity.FromGuid(bundleId))
      .Select(a => a.PrincipalToken)
      .OrderBy(t => t)
      .ToArrayAsync(TestContext.Current.CancellationToken);

  private async Task<int> CountJobsAsync()
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      return await db.IngestionJobs.CountAsync(TestContext.Current.CancellationToken);
    }
  }

  private async Task<HttpResponseMessage> SendAsync(string path, string token)
  {
    using (HttpRequestMessage request = new(HttpMethod.Get, path))
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      return await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
    }
  }

  private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, string token)
  {
    using (MultipartFormDataContent form = new())
    {
      ByteArrayContent file = new(Encoding.ASCII.GetBytes("%PDF-1.4 synthetic test document " + Guid.NewGuid()));
      file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
      form.Add(file, "file", "import.pdf");
      using (HttpRequestMessage request = new(HttpMethod.Post, "/api/documents/upload") { Content = form })
      {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
      }
    }
  }

  private static async Task<(Guid JobId, Guid BundleId)> ReadAcceptedAsync(HttpResponseMessage response)
  {
    Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
    {
      return (body.RootElement.GetProperty("jobId").GetGuid(), body.RootElement.GetProperty("bundleId").GetGuid());
    }
  }
}