using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Endpoints;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Services;

namespace Scrinium.API.Tests;

// POC-5 slice 5: type and tags at upload, the bulk Tag and Set type endpoints, and Tags created by people (decision 11).
public sealed class DocumentPropertiesBulkEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private const string UploadPath = "/api/documents/upload";
  private const string BulkTagsPath = "/api/bundles/tags";
  private const string BulkTypePath = "/api/bundles/document-type";
  private const string TagsPath = "/api/tags";
  private static readonly DateTimeOffset CreatedAt = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly ScriniumApiFactory _factory;

  public DocumentPropertiesBulkEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task Upload_TypeAndTags_SetsThemOnTheNewBundleWithTheUploadersEvents()
  {
    Identity type = await AddTypeAsync("Invoice", archived: false);
    Identity tag = await AddTagAsync("Finance", archived: false);

    (HttpStatusCode status, JsonElement body) = await UploadAsync(UserToken(), type.Value.ToString(), [tag.Value.ToString()]);

    Assert.Equal(HttpStatusCode.Accepted, status);
    Identity bundleId = Identity.FromGuid(body.GetProperty("bundleId").GetGuid());
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Bundle bundle = await db.Bundles.AsNoTracking().SingleAsync(b => b.Id == bundleId, TestContext.Current.CancellationToken);
      Assert.Equal(((Identity?)type, (Identity?)_factory.DevUserId), (bundle.DocumentTypeId, bundle.PropertiesChangedBy));
      Assert.Equal(tag, (await db.BundleTags.AsNoTracking().SingleAsync(t => t.BundleId == bundleId, TestContext.Current.CancellationToken)).TagId);
      string bundleText = bundleId.Value.ToString();
      OutboxMessage tagged = await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Type == OutboxMessageTypes.BundleTagged && m.Payload.Contains(bundleText), TestContext.Current.CancellationToken);
      Assert.Equal((ActorKind.User, _factory.DevUserId), (tagged.ActorKind, tagged.ActorPrincipalId));
      Assert.True(await db.OutboxMessages.AnyAsync(m => m.Type == OutboxMessageTypes.BundlePropertiesChanged && m.Payload.Contains(bundleText), TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task Upload_PropertiesWhenAppending_Returns400AndStoresNothing()
  {
    Identity tag = await AddTagAsync("Finance", archived: false);
    (_, JsonElement first) = await UploadAsync(UserToken(), null, []);
    int jobs = await CountJobsAsync();

    (HttpStatusCode status, JsonElement body) = await UploadAsync(UserToken(), null, [tag.Value.ToString()], first.GetProperty("bundleId").GetGuid());

    Assert.Equal((HttpStatusCode.BadRequest, DocumentIngestionService.PropertiesWhenAppendingMessage), (status, body.GetProperty("detail").GetString()));
    Assert.Equal(jobs, await CountJobsAsync());
  }

  [Theory]
  [InlineData("unknown type")]
  [InlineData("archived type")]
  [InlineData("archived tag")]
  [InlineData("not an id")]
  public async Task Upload_BadTypeOrTag_Returns400AndStoresNothing(string entry)
  {
    (string? type, string[] tags) = entry switch
    {
      "unknown type" => (Guid.NewGuid().ToString(), Array.Empty<string>()),
      "archived type" => ((await AddTypeAsync("Old", archived: true)).Value.ToString(), Array.Empty<string>()),
      "archived tag" => (null, new[] { (await AddTagAsync("Old", archived: true)).Value.ToString() }),
      _ => (null, new[] { "finance" }),
    };
    int jobs = await CountJobsAsync();

    (HttpStatusCode status, _) = await UploadAsync(UserToken(), type, tags);

    Assert.Equal(HttpStatusCode.BadRequest, status);
    Assert.Equal(jobs, await CountJobsAsync());
  }

  [Fact]
  public async Task Upload_ImportServiceWithTags_Returns403()
  {
    Identity tag = await AddTagAsync("Finance", archived: false);
    int jobs = await CountJobsAsync();

    (HttpStatusCode status, JsonElement body) = await UploadAsync(ServiceToken(), null, [tag.Value.ToString()]);

    Assert.Equal((HttpStatusCode.Forbidden, DocumentEndpoints.ServicePropertiesDetail), (status, body.GetProperty("detail").GetString()));
    Assert.Equal(jobs, await CountJobsAsync());
  }

  [Fact]
  public async Task BulkTags_MixedAccess_ReportsChangedUnchangedForbiddenAndNotFoundPerDocument()
  {
    Identity tag = await AddTagAsync("Reviewed", archived: false);
    Identity writable = await SeedBundleAsync(AccessLevel.Write);
    Identity already = await SeedBundleAsync(AccessLevel.Write);
    await TagDirectlyAsync(already, tag);
    Identity readOnly = await SeedBundleAsync(AccessLevel.Read);
    Identity hidden = await SeedBundleAsync(null);

    (HttpStatusCode status, JsonElement body) = await PostAsync(BulkTagsPath, new BulkTagsRequest([writable.Value, already.Value, readOnly.Value, hidden.Value], [tag.Value], null));

    Assert.Equal(HttpStatusCode.OK, status);
    List<JsonElement> results = body.GetProperty("results").EnumerateArray().ToList();
    Assert.Equal([writable.Value, already.Value, readOnly.Value, hidden.Value], results.Select(r => r.GetProperty("bundleId").GetGuid()));
    Assert.Equal([BulkOutcomes.Changed, BulkOutcomes.Unchanged, BulkOutcomes.Forbidden, BulkOutcomes.NotFound], results.Select(r => r.GetProperty("outcome").GetString()));
    Assert.Equal(tag.Value, Assert.Single(results[0].GetProperty("added").EnumerateArray()).GetGuid());
    Assert.Equal(TagChangePolicy.ReadOnlyReason, results[2].GetProperty("reason").GetString());
    Assert.Equal(JsonValueKind.Null, results[3].GetProperty("reason").ValueKind);
    Assert.Equal(1, await CountEventsAsync(OutboxMessageTypes.BundleTagged, writable));
    Assert.Equal(0, await CountEventsAsync(OutboxMessageTypes.BundleTagged, readOnly));
  }

  [Fact]
  public async Task BulkTags_Remove_ReportsTheRemovedTags()
  {
    Identity tag = await AddTagAsync("Done", archived: false);
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);
    await TagDirectlyAsync(bundle, tag);

    (_, JsonElement body) = await PostAsync(BulkTagsPath, new BulkTagsRequest([bundle.Value], null, [tag.Value]));

    JsonElement only = Assert.Single(body.GetProperty("results").EnumerateArray());
    Assert.Equal(BulkOutcomes.Changed, only.GetProperty("outcome").GetString());
    Assert.Equal(tag.Value, Assert.Single(only.GetProperty("removed").EnumerateArray()).GetGuid());
    Assert.Equal(1, await CountEventsAsync(OutboxMessageTypes.BundleUntagged, bundle));
  }

  [Theory]
  [InlineData(0)]
  [InlineData(101)]
  public async Task BulkTags_NoneOrTooManyDocuments_Returns400(int count)
  {
    Identity tag = await AddTagAsync("Limit", archived: false);
    List<Guid> ids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();

    (HttpStatusCode status, JsonElement body) = await PostAsync(BulkTagsPath, new BulkTagsRequest(ids, [tag.Value], null));

    Assert.Equal((HttpStatusCode.BadRequest, BundleBulkEndpoints.BadBundleIdsDetail), (status, body.GetProperty("detail").GetString()));
  }

  [Fact]
  public async Task BulkTags_HundredDocuments_IsAccepted()
  {
    Identity tag = await AddTagAsync("Hundred", archived: false);
    List<Guid> ids = Enumerable.Range(0, BundleBulkEndpoints.MaxBundles).Select(_ => Guid.NewGuid()).ToList();

    (HttpStatusCode status, JsonElement body) = await PostAsync(BulkTagsPath, new BulkTagsRequest(ids, [tag.Value], null));

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.All(body.GetProperty("results").EnumerateArray(), r => Assert.Equal(BulkOutcomes.NotFound, r.GetProperty("outcome").GetString()));
  }

  [Fact]
  public async Task BulkTags_NoChangeSameTagTwiceUnknownOrArchived_Returns400()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);
    Identity tag = await AddTagAsync("Twice", archived: false);
    Identity archived = await AddTagAsync("Old", archived: true);

    (HttpStatusCode empty, _) = await PostAsync(BulkTagsPath, new BulkTagsRequest([bundle.Value], [], []));
    (HttpStatusCode both, _) = await PostAsync(BulkTagsPath, new BulkTagsRequest([bundle.Value], [tag.Value], [tag.Value]));
    (HttpStatusCode unknown, _) = await PostAsync(BulkTagsPath, new BulkTagsRequest([bundle.Value], [Guid.NewGuid()], null));
    (HttpStatusCode old, _) = await PostAsync(BulkTagsPath, new BulkTagsRequest([bundle.Value], [archived.Value], null));

    Assert.Equal([HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest], new[] { empty, both, unknown, old });
  }

  [Fact]
  public async Task BulkType_MixedAccess_ReportsPerDocumentWithTheOldTypeAndBumpsTheVersion()
  {
    Identity oldType = await AddTypeAsync("Letter", archived: false);
    Identity newType = await AddTypeAsync("Contract", archived: false);
    Identity typed = await SeedBundleAsync(AccessLevel.Write, oldType);
    Identity same = await SeedBundleAsync(AccessLevel.Write, newType);
    Identity readOnly = await SeedBundleAsync(AccessLevel.Read);
    Identity hidden = await SeedBundleAsync(null);

    (HttpStatusCode status, JsonElement body) = await PostAsync(BulkTypePath, new BulkDocumentTypeRequest([typed.Value, same.Value, readOnly.Value, hidden.Value], newType.Value));

    Assert.Equal(HttpStatusCode.OK, status);
    List<JsonElement> results = body.GetProperty("results").EnumerateArray().ToList();
    Assert.Equal([BulkOutcomes.Changed, BulkOutcomes.Unchanged, BulkOutcomes.Forbidden, BulkOutcomes.NotFound], results.Select(r => r.GetProperty("outcome").GetString()));
    Assert.Equal(oldType.Value, results[0].GetProperty("previousDocumentTypeId").GetGuid());
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Bundle stored = await db.Bundles.AsNoTracking().SingleAsync(b => b.Id == typed, TestContext.Current.CancellationToken);
      Assert.Equal(((Identity?)newType, 2L), (stored.DocumentTypeId, stored.PropertiesVersion));
    }

    Assert.Equal(1, await CountEventsAsync(OutboxMessageTypes.BundlePropertiesChanged, typed));
    Assert.Equal(0, await CountEventsAsync(OutboxMessageTypes.BundlePropertiesChanged, same));
  }

  [Fact]
  public async Task BulkType_Clear_ReportsTheOldType()
  {
    Identity type = await AddTypeAsync("Memo", archived: false);
    Identity bundle = await SeedBundleAsync(AccessLevel.Write, type);

    (_, JsonElement body) = await PostAsync(BulkTypePath, new BulkDocumentTypeRequest([bundle.Value], null));

    JsonElement only = Assert.Single(body.GetProperty("results").EnumerateArray());
    Assert.Equal((BulkOutcomes.Changed, type.Value), (only.GetProperty("outcome").GetString(), only.GetProperty("previousDocumentTypeId").GetGuid()));
  }

  [Fact]
  public async Task BulkType_ArchivedOrUnknownTypeOrTooManyDocuments_Returns400()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);
    Identity archived = await AddTypeAsync("Old", archived: true);

    (HttpStatusCode old, _) = await PostAsync(BulkTypePath, new BulkDocumentTypeRequest([bundle.Value], archived.Value));
    (HttpStatusCode unknown, _) = await PostAsync(BulkTypePath, new BulkDocumentTypeRequest([bundle.Value], Guid.NewGuid()));
    (HttpStatusCode many, _) = await PostAsync(BulkTypePath, new BulkDocumentTypeRequest(Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()).ToList(), null));

    Assert.Equal([HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest], new[] { old, unknown, many });
  }

  [Fact]
  public async Task CreateTag_Person_Returns201WithTheTagAndAnEventWithTheActor()
  {
    string name = UniqueName("Intake");

    (HttpStatusCode status, JsonElement body) = await PostAsync(TagsPath, new TagRequest(name, "amber", null));

    Assert.Equal(HttpStatusCode.Created, status);
    Assert.Equal((name, "amber", false), (body.GetProperty("name").GetString(), body.GetProperty("color").GetString(), body.GetProperty("archived").GetBoolean()));
    string id = body.GetProperty("id").GetGuid().ToString();
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      OutboxMessage message = await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Type == OutboxMessageTypes.TagDefinitionChanged && m.Payload.Contains(id), TestContext.Current.CancellationToken);
      Assert.Equal((ActorKind.User, _factory.DevUserId), (message.ActorKind, message.ActorPrincipalId));
      Assert.Contains(nameof(ListChangeAction.Created), message.Payload, StringComparison.Ordinal);
    }
  }

  [Fact]
  public async Task CreateTag_ImportService_Returns403()
  {
    (HttpStatusCode status, JsonElement body) = await PostAsync(TagsPath, new TagRequest(UniqueName("Machine"), "teal", null), ServiceToken());

    Assert.Equal((HttpStatusCode.Forbidden, TagEndpoints.ServiceCreateDetail), (status, body.GetProperty("detail").GetString()));
  }

  [Theory]
  [InlineData("", "teal")]
  [InlineData("Valid", "magenta")]
  [InlineData("Valid", null)]
  public async Task CreateTag_InvalidValues_Returns400(string name, string? color)
  {
    (HttpStatusCode status, _) = await PostAsync(TagsPath, new TagRequest(name, color, null));

    Assert.Equal(HttpStatusCode.BadRequest, status);
  }

  [Fact]
  public async Task CreateTag_DuplicateNameIgnoringCase_Returns409WithTheExistingTag()
  {
    string name = UniqueName("Archive");
    Identity existing = await AddTagAsync(name, archived: true, unique: false);

    (HttpStatusCode status, JsonElement body) = await PostAsync(TagsPath, new TagRequest(name.ToUpperInvariant(), "teal", null));

    Assert.Equal(HttpStatusCode.Conflict, status);
    Assert.Equal((existing.Value, name, true), (body.GetProperty("id").GetGuid(), body.GetProperty("name").GetString(), body.GetProperty("archived").GetBoolean()));
  }

  private string UserToken() => TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

  private string ServiceToken() => TestTokens.Create(_factory.SigningKey, TestTokens.ServiceClaims(ScriniumApiFactory.ServiceClientId));

  private static string UniqueName(string prefix) => prefix + " " + Guid.NewGuid().ToString("N")[..8];

  private async Task<Identity> SeedBundleAsync(AccessLevel? level, Identity? type = null)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), await _factory.DocumentNumbers.NextAsync(TestContext.Current.CancellationToken), CreatedAt, _factory.DevUserId);
    bundle.SetDocumentType(type);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.Bundles.Add(bundle);
      db.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle.Id, level is null ? "user_someone-else" : _factory.DevUserToken, level ?? AccessLevel.Manage, AclSource.Person, DateTimeOffset.UnixEpoch, null));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return bundle.Id;
  }

  private async Task<Identity> AddTypeAsync(string name, bool archived)
  {
    DocumentType type = DocumentType.Create(Identity.FromGuid(Guid.NewGuid()), UniqueName(name), null, CreatedAt, _factory.DevUserId);
    if (archived)
    {
      type.Archive(CreatedAt);
    }

    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.DocumentTypes.Add(type);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return type.Id;
  }

  private async Task<Identity> AddTagAsync(string name, bool archived, bool unique = true)
  {
    Tag tag = Tag.Create(Identity.FromGuid(Guid.NewGuid()), unique ? UniqueName(name) : name, TagColor.Teal, null, CreatedAt, _factory.DevUserId);
    if (archived)
    {
      tag.Archive(CreatedAt);
    }

    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.Tags.Add(tag);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return tag.Id;
  }

  private async Task TagDirectlyAsync(Identity bundle, Identity tag)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.BundleTags.Add(BundleTag.Create(bundle, tag, CreatedAt, _factory.DevUserId));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
  }

  private async Task<int> CountJobsAsync()
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      return await db.IngestionJobs.CountAsync(TestContext.Current.CancellationToken);
    }
  }

  private async Task<int> CountEventsAsync(string type, Identity bundle)
  {
    string bundleText = bundle.Value.ToString();
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      return await db.OutboxMessages.CountAsync(m => m.Type == type && m.Payload.Contains(bundleText), TestContext.Current.CancellationToken);
    }
  }

  private async Task<(HttpStatusCode Status, JsonElement Body)> UploadAsync(string token, string? documentTypeId, IReadOnlyList<string> tags, Guid? bundleId = null)
  {
    using (MultipartFormDataContent form = new())
    {
      ByteArrayContent file = new(Encoding.ASCII.GetBytes("%PDF-1.4 synthetic properties document " + Guid.NewGuid()));
      file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
      form.Add(file, "file", "properties.pdf");
      if (documentTypeId is not null)
      {
        form.Add(new StringContent(documentTypeId), DocumentEndpoints.DocumentTypeIdField);
      }

      foreach (string tag in tags)
      {
        form.Add(new StringContent(tag), DocumentEndpoints.TagField);
      }

      if (bundleId is { } id)
      {
        form.Add(new StringContent(id.ToString()), "bundleId");
      }

      using (HttpRequestMessage request = new(HttpMethod.Post, UploadPath) { Content = form })
      {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await ReadAsync(await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken));
      }
    }
  }

  private async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(string path, object body, string? token = null)
  {
    using (HttpRequestMessage request = new(HttpMethod.Post, path) { Content = JsonContent.Create(body) })
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? UserToken());
      return await ReadAsync(await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken));
    }
  }

  private static async Task<(HttpStatusCode Status, JsonElement Body)> ReadAsync(HttpResponseMessage response)
  {
    string text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    Assert.True(response.StatusCode != HttpStatusCode.InternalServerError, text);
    using (JsonDocument body = JsonDocument.Parse(text.Length == 0 ? "{}" : text))
    {
      return (response.StatusCode, body.RootElement.Clone());
    }
  }
}