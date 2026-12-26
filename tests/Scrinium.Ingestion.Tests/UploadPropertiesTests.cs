using System.Text;
using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services;

namespace Scrinium.Ingestion.Tests;

// POC-5 slice 5: the document type and tags a person picks as they upload, set on the new bundle in its transaction.
public sealed class UploadPropertiesTests : IDisposable
{
  private static readonly DateTimeOffset Now = IngestionHarness.Start;

  private readonly IngestionHarness _harness = new();
  private int _files;

  private ScriniumDbContext Db => _harness.Db;

  public void Dispose() => _harness.Dispose();

  [Fact]
  public async Task IngestDocumentAsync_TypeAndTags_SetsThemOnTheNewBundleWithEventsAndTheUploadersActor()
  {
    Identity type = await AddTypeAsync("Invoice");
    Identity finance = await AddTagAsync("Finance");
    Identity urgent = await AddTagAsync("Urgent");

    IngestionAccepted accepted = await UploadAsync(new UploadProperties(type, [finance, urgent, finance]));

    Db.ChangeTracker.Clear();
    Bundle bundle = await Db.Bundles.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(((Identity?)type, 2L, (Identity?)IngestionHarness.Uploader, (DateTimeOffset?)Now), (bundle.DocumentTypeId, bundle.PropertiesVersion, bundle.PropertiesChangedBy, bundle.PropertiesChangedAt));
    List<BundleTag> rows = await Db.BundleTags.AsNoTracking().Where(t => t.BundleId == accepted.BundleId).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(new[] { finance, urgent }.OrderBy(id => id.Value), rows.Select(r => r.TagId).OrderBy(id => id.Value));
    Assert.All(rows, r => Assert.Equal((IngestionHarness.Uploader, Now), (r.AddedBy, r.AddedAt)));
    OutboxMessage changed = Assert.Single(await EventsAsync(OutboxMessageTypes.BundlePropertiesChanged));
    TestActors.AssertRecorded(TestActors.Person, Now, changed);
    Assert.Contains(type.Value.ToString(), changed.Payload, StringComparison.Ordinal);
    List<OutboxMessage> tagged = await EventsAsync(OutboxMessageTypes.BundleTagged);
    Assert.Equal(2, tagged.Count);
    Assert.All(tagged, m => TestActors.AssertRecorded(TestActors.Person, Now, m));

    // Only the BundleIndexed every new bundle gets: its sheets bring the properties to the index.
    Assert.Single(await EventsAsync(OutboxMessageTypes.BundleIndexed));
  }

  // WORK-1
  [Fact]
  public async Task IngestDocumentAsync_TypeWithStatuses_StartsAtTheTypesFirstActiveStatus()
  {
    Identity type = await AddTypeAsync("Invoice");
    Status old = Status.Create(Identity.FromGuid(Guid.NewGuid()), "Old", StatusCategory.New, null, Now, IngestionHarness.Uploader);
    old.Archive(Now);
    Status received = Status.Create(Identity.FromGuid(Guid.NewGuid()), "Received", StatusCategory.New, null, Now, IngestionHarness.Uploader);
    Db.Statuses.AddRange(old, received);
    Db.DocumentTypeStatuses.AddRange(DocumentTypeStatus.Create(type, old.Id, 0), DocumentTypeStatus.Create(type, received.Id, 1));
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);

    await UploadAsync(new UploadProperties(type, []));

    Db.ChangeTracker.Clear();
    Bundle bundle = await Db.Bundles.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(((Identity?)received.Id, (DateTimeOffset?)Now), (bundle.StatusId, bundle.StatusChangedAt));
  }

  [Fact]
  public async Task IngestDocumentAsync_NoProperties_LeavesVersionOneAndWritesNoPropertyEvents()
  {
    await UploadAsync(UploadProperties.None);

    Bundle bundle = await Db.Bundles.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((1L, (Identity?)null), (bundle.PropertiesVersion, bundle.PropertiesChangedBy));
    Assert.Empty(await EventsAsync(OutboxMessageTypes.BundlePropertiesChanged));
    Assert.Empty(await EventsAsync(OutboxMessageTypes.BundleTagged));
  }

  [Fact]
  public async Task IngestDocumentAsync_PropertiesWhenAppending_IsRefusedAndStoresNothing()
  {
    IngestionAccepted first = await UploadAsync(UploadProperties.None);
    Identity tag = await AddTagAsync("Finance");
    int files = await Db.SourceFiles.CountAsync(TestContext.Current.CancellationToken);

    UploadPropertiesRejectedException ex = await Assert.ThrowsAsync<UploadPropertiesRejectedException>(() => UploadAsync(new UploadProperties(null, [tag]), first.BundleId));

    Assert.Equal((DocumentIngestionService.PropertiesWhenAppendingMessage, false), (ex.Message, ex.Forbidden));
    await AssertNothingMoreStoredAsync(files, uploads: 1);
  }

  [Theory]
  [InlineData("unknown type")]
  [InlineData("archived type")]
  [InlineData("unknown tag")]
  [InlineData("archived tag")]
  public async Task IngestDocumentAsync_UnknownOrArchivedEntry_IsInvalidAndStoresNothing(string entry)
  {
    Identity unknown = Identity.FromGuid(Guid.NewGuid());
    UploadProperties properties = entry switch
    {
      "unknown type" => new UploadProperties(unknown, []),
      "archived type" => new UploadProperties(await AddTypeAsync("Old", archived: true), []),
      "unknown tag" => new UploadProperties(null, [await AddTagAsync("Finance"), unknown]),
      _ => new UploadProperties(null, [await AddTagAsync("Old", archived: true)]),
    };

    UploadPropertiesRejectedException ex = await Assert.ThrowsAsync<UploadPropertiesRejectedException>(() => UploadAsync(properties));

    Assert.False(ex.Forbidden);
    await AssertNothingMoreStoredAsync(0, uploads: 0);
    Assert.Equal(0, await Db.Bundles.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IngestDocumentAsync_UploaderWithoutWriteOnTheNewBundle_IsForbiddenByThePolicy()
  {
    // A service gets no entry of its own on what it uploads, so the policy sees no level.
    Identity tag = await AddTagAsync("Finance");
    Identity service = Identity.FromGuid(Guid.NewGuid());
    Uploader uploader = new(service, [], UploadDefaults.ForService(TestPrincipals.Staff));

    UploadPropertiesRejectedException ex;
    using (MemoryStream stream = new(Encoding.UTF8.GetBytes("%PDF-1.4 service upload")))
    {
      ex = await Assert.ThrowsAsync<UploadPropertiesRejectedException>(() => _harness.Upload.IngestDocumentAsync(stream, "fax.pdf", ContentTypes.Pdf, null, uploader, new UploadProperties(null, [tag]), TestContext.Current.CancellationToken));
    }

    Assert.Equal((TagChangePolicy.ReadOnlyReason, true), (ex.Message, ex.Forbidden));
    await AssertNothingMoreStoredAsync(0, uploads: 0);
  }

  [Fact]
  public async Task IngestDocumentAsync_TypeAndTags_StayOnTheBundleWhenItsSheetsArrive()
  {
    Identity type = await AddTypeAsync("Invoice");
    Identity tag = await AddTagAsync("Finance");
    IngestionAccepted accepted = await UploadAsync(new UploadProperties(type, [tag]));

    await _harness.ProcessAllAsync();

    Db.ChangeTracker.Clear();
    Bundle bundle = (await new Infrastructure.Persistence.Repositories.BundleRepository(Db).GetByIdAsync(accepted.BundleId, TestContext.Current.CancellationToken))!;
    Assert.Equal(((Identity?)type, tag), (bundle.DocumentTypeId, Assert.Single(bundle.TagIds)));
    Assert.NotEmpty(await Db.Sheets.Where(s => s.BundleId == accepted.BundleId).ToListAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IngestDocumentAsync_AccessTag_WritesItsGrantRowsAtCreation()
  {
    string coding = PrincipalTokens.ForGroup(Identity.FromGuid(new Guid("92000000-0000-4000-8000-000000000002")));
    Identity tag = await AddAccessTagAsync(coding);

    IngestionAccepted accepted = await UploadAsync(new UploadProperties(null, [tag]));

    Db.ChangeTracker.Clear();
    Acl grant = await Db.Acls.AsNoTracking().SingleAsync(a => a.ResourceId == accepted.BundleId && a.Source == AclSource.TagGrant, TestContext.Current.CancellationToken);
    Assert.Equal((coding, AccessLevel.Write, tag), (grant.PrincipalToken, grant.Level, grant.SourceTagId));
    Assert.Single(await EventsAsync(OutboxMessageTypes.BundleAccessChanged));
  }

  [Fact]
  public async Task IngestDocumentAsync_AccessTagFromAService_IsForbidden()
  {
    Identity tag = await AddAccessTagAsync(PrincipalTokens.ForGroup(TestPrincipals.Staff));
    Identity service = Identity.FromGuid(Guid.NewGuid());
    Uploader uploader = new(service, [], UploadDefaults.ForService(TestPrincipals.Staff));

    using (MemoryStream stream = new(Encoding.UTF8.GetBytes("%PDF-1.4 service access tag")))
    {
      UploadPropertiesRejectedException ex = await Assert.ThrowsAsync<UploadPropertiesRejectedException>(
        () => _harness.Upload.IngestDocumentAsync(stream, "service.pdf", ContentTypes.Pdf, null, uploader, new UploadProperties(null, [tag]), TestContext.Current.CancellationToken));

      Assert.True(ex.Forbidden);
    }
  }

  private async Task<Identity> AddAccessTagAsync(string groupToken)
  {
    Tag tag = Tag.Create(_harness.Ids.NewId(), "Coding", TagColor.Teal, null, Now, TestPrincipals.Alice, TagKind.Access);
    AccessTagRepository repository = new(Db, _harness.Ids, TestActors.PersonOrigin, _harness.Time);
    await repository.AddAsync(tag, [new AccessTagGrantSpec(groupToken, AccessLevel.Write, false)], AccessTagDelegation.None, TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    return tag.Id;
  }

  private async Task<IngestionAccepted> UploadAsync(UploadProperties properties, Identity? bundleId = null)
  {
    using (MemoryStream stream = new(Encoding.UTF8.GetBytes("%PDF-1.4 properties " + Interlocked.Increment(ref _files))))
    {
      Uploader uploader = new(IngestionHarness.Uploader, IngestionHarness.CallerTokens, AccessEntry.ForTokens(IngestionHarness.CallerTokens, AccessLevel.Manage, AclSource.UploadDefault));
      return await _harness.Upload.IngestDocumentAsync(stream, "properties.pdf", ContentTypes.Pdf, bundleId, uploader, properties, TestContext.Current.CancellationToken);
    }
  }

  private async Task AssertNothingMoreStoredAsync(int sourceFiles, int uploads)
  {
    Db.ChangeTracker.Clear();
    List<SourceFile> files = await Db.SourceFiles.ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(sourceFiles, files.Count);
    // Every blob written is a stored file's own.
    Assert.Equal(uploads, _harness.Storage.Puts.Count);
    Assert.Equal(files.Select(f => (SourceFileKeys.For(f.Id), ContentTypes.Pdf)).Order(), _harness.Storage.Puts.Order());
    Assert.Empty(await Db.BundleTags.ToListAsync(TestContext.Current.CancellationToken));
  }

  private async Task<Identity> AddTypeAsync(string name, bool archived = false)
  {
    DocumentType type = DocumentType.Create(_harness.Ids.NewId(), name, null, Now, TestPrincipals.Alice);
    if (archived)
    {
      type.Archive(Now);
    }

    Db.DocumentTypes.Add(type);
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    return type.Id;
  }

  private async Task<Identity> AddTagAsync(string name, bool archived = false)
  {
    Tag tag = Tag.Create(_harness.Ids.NewId(), name, TagColor.Teal, null, Now, TestPrincipals.Alice);
    if (archived)
    {
      tag.Archive(Now);
    }

    Db.Tags.Add(tag);
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    return tag.Id;
  }

  private async Task<List<OutboxMessage>> EventsAsync(string type) =>
    await Db.OutboxMessages.AsNoTracking().Where(m => m.Type == type).ToListAsync(TestContext.Current.CancellationToken);
}