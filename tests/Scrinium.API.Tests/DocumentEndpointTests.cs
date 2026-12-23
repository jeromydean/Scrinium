using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Endpoints;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.API.Tests;

// POST /api/documents/upload answers 202 before processing; GET /api/documents/uploads/{jobId} tells how
// processing is going. The jobs are moved through their stages with the real repository, as the
// processing worker would.
public sealed class DocumentEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private const string UploadPath = "/api/documents/upload";
  private const string Worker = "test-worker";
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(10);
  private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

  private readonly ScriniumApiFactory _factory;

  public DocumentEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task Upload_ValidFile_Returns202WithTheStatusLocationAndTheJobBundleAndNumber()
  {
    HttpResponseMessage response = await PostPdfAsync(DevUserJwt());

    Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
    {
      Guid jobId = body.RootElement.GetProperty("jobId").GetGuid();
      Guid bundleId = body.RootElement.GetProperty("bundleId").GetGuid();
      long documentNumber = body.RootElement.GetProperty("documentNumber").GetInt64();
      Assert.Equal(StatusPath(jobId), response.Headers.Location?.AbsolutePath);
      using (ScriniumDbContext db = _factory.CreateDbContext())
      {
        IngestionJob job = await db.IngestionJobs.SingleAsync(j => j.Id == Identity.FromGuid(jobId), TestContext.Current.CancellationToken);
        Bundle bundle = await db.Bundles.SingleAsync(b => b.Id == job.BundleId, TestContext.Current.CancellationToken);
        Assert.Equal((bundle.Id.Value, bundle.DocumentNumber), (bundleId, documentNumber));
      }
    }
  }

  [Fact]
  public async Task UploadStatus_JustUploaded_Returns200Processing()
  {
    UploadIds upload = await UploadAsync();

    JsonElement status = await GetStatusAsync(upload.JobId, DevUserJwt(), HttpStatusCode.OK);

    Assert.Equal("Processing", status.GetProperty("state").GetString());
    Assert.Equal(upload.BundleId, status.GetProperty("bundleId").GetGuid());
    Assert.Equal(upload.DocumentNumber, status.GetProperty("documentNumber").GetInt64());
    Assert.Equal(JsonValueKind.Null, status.GetProperty("error").ValueKind);
  }

  [Fact]
  public async Task UploadStatus_JobDone_Returns200Ready()
  {
    UploadIds upload = await UploadAsync();
    await FinishJobAsync(upload.JobId, (repository, id) => repository.AdvanceAsync(id, Worker, IngestionStage.Attach, null, Lease, TestContext.Current.CancellationToken));

    JsonElement status = await GetStatusAsync(upload.JobId, DevUserJwt(), HttpStatusCode.OK);

    Assert.Equal("Ready", status.GetProperty("state").GetString());
  }

  [Fact]
  public async Task UploadStatus_JobRejected_Returns200FailedWithTheReason()
  {
    UploadIds upload = await UploadAsync();
    await FinishJobAsync(upload.JobId, (repository, id) => repository.FailAsync(id, Worker, "IngestionRejectedException: No pages were found in test.pdf.", "No pages were found in test.pdf.", TestContext.Current.CancellationToken));

    JsonElement status = await GetStatusAsync(upload.JobId, DevUserJwt(), HttpStatusCode.OK);

    Assert.Equal("Failed", status.GetProperty("state").GetString());
    Assert.Equal("No pages were found in test.pdf.", status.GetProperty("error").GetString());
  }

  [Fact]
  public async Task UploadStatus_JobFailedForAnotherReason_HidesTheDetails()
  {
    UploadIds upload = await UploadAsync();
    await FinishJobAsync(upload.JobId, (repository, id) => repository.FailAsync(id, Worker, "HttpRequestException: renderer at 10.0.0.5 down", null, TestContext.Current.CancellationToken));

    JsonElement status = await GetStatusAsync(upload.JobId, DevUserJwt(), HttpStatusCode.OK);

    Assert.Equal(UploadStatus.GenericError, status.GetProperty("error").GetString());
  }

  [Fact]
  public async Task UploadStatus_UnknownJob_Returns404()
  {
    await GetStatusAsync(Guid.NewGuid(), DevUserJwt(), HttpStatusCode.NotFound);
  }

  [Fact]
  public async Task UploadStatus_AnotherUsersUpload_Returns404()
  {
    UploadIds upload = await UploadAsync();
    Dictionary<string, object> stranger = new()
    {
      ["sub"] = "stranger",
      ["aud"] = TestTokens.Audience,
      ["role"] = new List<string> { "outsider" },
    };

    await GetStatusAsync(upload.JobId, TestTokens.Create(_factory.SigningKey, stranger), HttpStatusCode.NotFound);
  }

  [Fact]
  public async Task UploadStatus_NoToken_Returns401()
  {
    UploadIds upload = await UploadAsync();

    using (HttpRequestMessage request = new(HttpMethod.Get, StatusPath(upload.JobId)))
    {
      HttpResponseMessage response = await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
      Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
  }

  private static string StatusPath(Guid jobId) => "/api/documents/uploads/" + Uri.EscapeDataString(jobId.ToString());

  private string DevUserJwt() => TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

  private async Task<UploadIds> UploadAsync()
  {
    HttpResponseMessage response = await PostPdfAsync(DevUserJwt());
    Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    UploadAcceptedResponse? body = JsonSerializer.Deserialize<UploadAcceptedResponse>(
      await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
      WebJson);
    Assert.NotNull(body);
    return new UploadIds(body.JobId, body.BundleId, body.DocumentNumber);
  }

  private async Task FinishJobAsync(Guid jobId, Func<IngestionJobRepository, Identity, Task<bool>> finish)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      IngestionJobRepository repository = new(db, TimeProvider.System);

      // Other tests of this class leave jobs behind; claim until this one is held.
      while (await repository.ClaimAsync(Worker, Lease, TestContext.Current.CancellationToken) is IngestionJob claimed)
      {
        if (claimed.Id.Value == jobId)
        {
          Assert.True(await finish(repository, claimed.Id));
          return;
        }
      }

      Assert.Fail("The job could not be claimed.");
    }
  }

  private async Task<JsonElement> GetStatusAsync(Guid jobId, string token, HttpStatusCode expected)
  {
    using (HttpRequestMessage request = new(HttpMethod.Get, StatusPath(jobId)))
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      HttpResponseMessage response = await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
      Assert.Equal(expected, response.StatusCode);
      using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
      {
        return body.RootElement.Clone();
      }
    }
  }

  private async Task<HttpResponseMessage> PostPdfAsync(string token)
  {
    using (MultipartFormDataContent form = new())
    {
      // Unique content, so each upload stores its own file and gets its own owning job.
      ByteArrayContent file = new(Encoding.ASCII.GetBytes("%PDF-1.4 synthetic test document " + Guid.NewGuid()));
      file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
      form.Add(file, "file", "test.pdf");

      using (HttpRequestMessage request = new(HttpMethod.Post, UploadPath) { Content = form })
      {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
      }
    }
  }

  private sealed record UploadIds(Guid JobId, Guid BundleId, long DocumentNumber);
}