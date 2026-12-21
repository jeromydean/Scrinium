using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

public sealed class DocumentUploadAuthenticationTests : IClassFixture<ScriniumApiFactory>
{
  private const string UploadPath = "/api/documents/upload";

  private static readonly string[] DevUserAclTokens =
  [
    "dept_engineering",
    "role_document:read",
    "role_document:write",
    "role_user",
    "user_" + TestTokens.DevUserSubject,
  ];

  private readonly ScriniumApiFactory _factory;

  public DocumentUploadAuthenticationTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task Upload_NoToken_Returns401()
  {
    HttpResponseMessage response = await PostPdfAsync(token: null);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task Upload_DevUserToken_IsAcceptedAndWritesUserRoleAndDepartmentAclRows()
  {
    string token = TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

    HttpResponseMessage response = await PostPdfAsync(token);

    Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    Identity bundleId = await ReadBundleIdAsync(response);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      List<Acl> acls = await db.Acls.ToListAsync(TestContext.Current.CancellationToken);
      string[] bundleTokens = acls
        .Where(a => a.ResourceId == bundleId)
        .Select(a => a.PrincipalToken)
        .Order(StringComparer.Ordinal)
        .ToArray();
      Assert.Equal(DevUserAclTokens, bundleTokens);
    }
  }

  [Fact]
  public async Task Upload_DevUserToken_RecordsTheSubjectAsUploaderOfTheJobAndCreatorOfTheBundle()
  {
    string token = TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

    HttpResponseMessage response = await PostPdfAsync(token);

    Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    Identity bundleId = await ReadBundleIdAsync(response);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      // The sheets come later, from the processing worker; they copy the job's uploader.
      IngestionJob job = await db.IngestionJobs.SingleAsync(j => j.BundleId == bundleId, TestContext.Current.CancellationToken);
      Assert.Equal(TestTokens.DevUserSubject, job.UploadedBy);
      Bundle bundle = await db.Bundles.SingleAsync(b => b.Id == bundleId, TestContext.Current.CancellationToken);
      Assert.Equal(TestTokens.DevUserSubject, bundle.CreatedBy);
    }
  }

  [Fact]
  public async Task Upload_ValidTokenWithRolesButNoSubject_Returns403AndIngestsNothing()
  {
    Dictionary<string, object> claims = TestTokens.DevUserClaims();
    claims.Remove("sub");
    string token = TestTokens.Create(_factory.SigningKey, claims);
    int jobsBefore = await CountJobsAsync();

    HttpResponseMessage response = await PostPdfAsync(token);

    Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    Assert.Equal(jobsBefore, await CountJobsAsync());
  }

  [Fact]
  public async Task Upload_TokenSignedWithUnknownKey_Returns401()
  {
    string token = TestTokens.Create(TestTokens.CreateSigningKey(), TestTokens.DevUserClaims());

    HttpResponseMessage response = await PostPdfAsync(token);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task Upload_TokenForAnotherAudience_Returns401()
  {
    Dictionary<string, object> claims = TestTokens.DevUserClaims();
    claims["aud"] = "account";
    string token = TestTokens.Create(_factory.SigningKey, claims);

    HttpResponseMessage response = await PostPdfAsync(token);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task Upload_ExpiredToken_Returns401()
  {
    string token = TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims(), expired: true);

    HttpResponseMessage response = await PostPdfAsync(token);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task Upload_ValidTokenWithoutIdRoleOrDepartmentClaims_Returns403()
  {
    Dictionary<string, object> claims = new()
    {
      ["aud"] = TestTokens.Audience,
      ["preferred_username"] = "service-without-identity",
    };
    string token = TestTokens.Create(_factory.SigningKey, claims);

    HttpResponseMessage response = await PostPdfAsync(token);

    Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
  }

  private async Task<HttpResponseMessage> PostPdfAsync(string? token)
  {
    HttpClient client = _factory.CreateClient();
    using (MultipartFormDataContent form = new())
    {
      ByteArrayContent file = new(Encoding.ASCII.GetBytes("%PDF-1.4 synthetic test document"));
      file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
      form.Add(file, "file", "test.pdf");

      using (HttpRequestMessage request = new(HttpMethod.Post, UploadPath) { Content = form })
      {
        if (token is not null)
        {
          request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await client.SendAsync(request);
      }
    }
  }

  private async Task<int> CountJobsAsync()
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      return await db.IngestionJobs.CountAsync(TestContext.Current.CancellationToken);
    }
  }

  private static async Task<Identity> ReadBundleIdAsync(HttpResponseMessage response)
  {
    using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
    {
      return Identity.FromGuid(body.RootElement.GetProperty("bundleId").GetGuid());
    }
  }
}