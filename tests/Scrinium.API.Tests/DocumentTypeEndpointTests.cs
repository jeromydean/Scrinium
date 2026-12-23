using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Endpoints;
using Scrinium.Core.Constants;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

// POC-5 slice 1: GET /api/document-types and /api/admin/document-types (the shared list behaviour is in TagEndpointTests).
public sealed class DocumentTypeEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private const string AdminPath = "/api/admin/document-types";

  private readonly ScriniumApiFactory _factory;

  public DocumentTypeEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task CreateAndList_RecordsManagerThenUser_ReturnsTheTypeWithoutAdminFields()
  {
    string name = UniqueName("Contract");

    (HttpStatusCode created, JsonElement body) = await SendAsync(HttpMethod.Post, AdminPath, AdminToken(), new DocumentTypeRequest(name, "Signed agreements"));
    (HttpStatusCode listed, JsonElement list) = await SendAsync(HttpMethod.Get, "/api/document-types", UserToken());

    Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (created, listed));
    Guid id = body.GetProperty("id").GetGuid();
    JsonElement entry = list.EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == id);
    Assert.Equal((name, "Signed agreements"), (entry.GetProperty("name").GetString(), entry.GetProperty("description").GetString()));
    Assert.False(entry.TryGetProperty("documents", out _));
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Assert.True(await db.OutboxMessages.AnyAsync(m => m.Type == OutboxMessageTypes.DocumentTypeDefinitionChanged && m.Payload.Contains(id.ToString()), TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task Create_WithoutMetadataManage_Returns403()
  {
    (HttpStatusCode status, _) = await SendAsync(HttpMethod.Post, AdminPath, UserToken(), new DocumentTypeRequest("Contract", null));

    Assert.Equal(HttpStatusCode.Forbidden, status);
  }

  [Fact]
  public async Task Create_EightyOneCharacterName_Returns400()
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Post, AdminPath, AdminToken(), new DocumentTypeRequest(new string('a', 81), null));

    Assert.Equal(HttpStatusCode.BadRequest, status);
    Assert.Equal("The name can be at most 80 characters.", body.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task Create_DuplicateName_Returns409()
  {
    string name = UniqueName("Invoice");
    await SendAsync(HttpMethod.Post, AdminPath, AdminToken(), new DocumentTypeRequest(name, null));

    (HttpStatusCode status, _) = await SendAsync(HttpMethod.Post, AdminPath, AdminToken(), new DocumentTypeRequest(name.ToLowerInvariant(), null));

    Assert.Equal(HttpStatusCode.Conflict, status);
  }

  [Fact]
  public async Task Delete_TypeOnTwoDocuments_Returns409WithTheCount()
  {
    (_, JsonElement body) = await SendAsync(HttpMethod.Post, AdminPath, AdminToken(), new DocumentTypeRequest(UniqueName("Used"), null));
    Guid id = body.GetProperty("id").GetGuid();
    await TypeNewBundleAsync(Identity.FromGuid(id));
    await TypeNewBundleAsync(Identity.FromGuid(id));

    (HttpStatusCode status, JsonElement problem) = await SendAsync(HttpMethod.Delete, AdminPath + "/" + id, AdminToken());

    Assert.Equal(HttpStatusCode.Conflict, status);
    Assert.Equal(ListEndpointSupport.InUseDetail(2), problem.GetProperty("detail").GetString());
    Assert.Equal("Used by 2 documents; archive it instead.", ListEndpointSupport.InUseDetail(2));
  }

  [Fact]
  public async Task ArchiveThenDelete_UnusedType_Returns200Then204()
  {
    (_, JsonElement body) = await SendAsync(HttpMethod.Post, AdminPath, AdminToken(), new DocumentTypeRequest(UniqueName("Old"), null));
    Guid id = body.GetProperty("id").GetGuid();

    (HttpStatusCode archived, JsonElement after) = await SendAsync(HttpMethod.Post, AdminPath + "/" + id + "/archive", AdminToken());
    (HttpStatusCode deleted, _) = await SendAsync(HttpMethod.Delete, AdminPath + "/" + id, AdminToken());

    Assert.Equal((HttpStatusCode.OK, true, HttpStatusCode.NoContent), (archived, after.GetProperty("archived").GetBoolean(), deleted));
  }

  private static string UniqueName(string prefix) => prefix + " " + Guid.NewGuid().ToString("N")[..8];

  private string AdminToken() =>
    TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "admin", [TestTokens.AdminsGroupId]));

  private string UserToken() => TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

  private async Task TypeNewBundleAsync(Identity typeId)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), await _factory.DocumentNumbers.NextAsync(TestContext.Current.CancellationToken), DateTimeOffset.UtcNow, _factory.DevUserId);
      bundle.SetDocumentType(typeId);
      db.Bundles.Add(bundle);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
  }

  private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpMethod method, string path, string token, object? json = null)
  {
    using (HttpRequestMessage request = new(method, path))
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      if (json is not null)
      {
        request.Content = JsonContent.Create(json);
      }

      HttpResponseMessage response = await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
      string text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
      Assert.True(response.StatusCode != HttpStatusCode.InternalServerError, text);
      using (JsonDocument body = JsonDocument.Parse(text.Length == 0 ? "{}" : text))
      {
        return (response.StatusCode, body.RootElement.Clone());
      }
    }
  }
}