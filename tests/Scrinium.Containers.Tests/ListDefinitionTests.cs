using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Containers.Tests;

// POC-5 slice 1: the tag and document type lists on PostgreSQL: the unique name keys, the restrict-delete
// foreign keys from BundleTags and Bundles, and the use counts' GROUP BY. The class shares one database:
// each test makes its own names and bundles.
public sealed class ListDefinitionTests
{
  private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly PostgresFixture _postgres;
  private readonly FakeTimeProvider _time = new(Now);
  private readonly UuidV7IdGenerator _ids;

  public ListDefinitionTests(PostgresFixture postgres)
  {
    _postgres = postgres;
    _ids = new UuidV7IdGenerator(_time);
  }

  [ContainerFact]
  public async Task SaveChanges_TwoTagsWithTheSameNameKey_IsRefusedByTheUniqueIndex()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    string name = UniqueName();
    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.Tags.Add(NewTag(name));
      await context.SaveChangesAsync(ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.Tags.Add(NewTag(name.ToLowerInvariant()));

      await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(ct));
    }
  }

  [ContainerFact]
  public async Task SaveChanges_TwoDocumentTypesWithTheSameNameKey_IsRefusedByTheUniqueIndex()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    string name = UniqueName();
    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.DocumentTypes.Add(NewType(name));
      await context.SaveChangesAsync(ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.DocumentTypes.Add(NewType(name.ToUpperInvariant()));

      await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(ct));
    }
  }

  [ContainerFact]
  public async Task Delete_TagOnABundle_IsRefusedByTheForeignKeyAndTheRepositoryAnswersInUse()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    Tag tag = NewTag(UniqueName());
    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.Tags.Add(tag);
      await context.SaveChangesAsync(ct);
    }

    await AddBundleAsync(database, null, tag.Id, ct);
    await AddBundleAsync(database, null, tag.Id, ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.Tags.Remove(await context.Tags.SingleAsync(t => t.Id == tag.Id, ct));
      await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(ct));
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      TagRepository repository = new(context, _ids, TestActors.PersonOrigin, _time);
      Assert.Equal(2, (await repository.CountUsesAsync([tag.Id], ct))[tag.Id]);
      Assert.Equal(ListSaveStatus.InUse, await repository.DeleteAsync(tag.Id, ct));
    }
  }

  [ContainerFact]
  public async Task Delete_DocumentTypeOnABundle_IsRefusedByTheForeignKeyAndTheRepositoryAnswersInUse()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    DocumentType type = NewType(UniqueName());
    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.DocumentTypes.Add(type);
      await context.SaveChangesAsync(ct);
    }

    await AddBundleAsync(database, type.Id, null, ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.DocumentTypes.Remove(await context.DocumentTypes.SingleAsync(t => t.Id == type.Id, ct));
      await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(ct));
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      DocumentTypeRepository repository = new(context, _ids, TestActors.PersonOrigin, _time);
      Assert.Equal(1, (await repository.CountUsesAsync([type.Id], ct))[type.Id]);
      Assert.Equal(ListSaveStatus.InUse, await repository.DeleteAsync(type.Id, ct));
    }
  }

  [ContainerFact]
  public async Task DeleteBundle_WithTags_CascadesToItsTagRows()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    Tag tag = NewTag(UniqueName());
    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.Tags.Add(tag);
      await context.SaveChangesAsync(ct);
    }

    Identity bundleId = await AddBundleAsync(database, null, tag.Id, ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      await context.Bundles.Where(b => b.Id == bundleId).ExecuteDeleteAsync(ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      Assert.False(await context.BundleTags.AnyAsync(t => t.BundleId == bundleId, ct));
      TagRepository repository = new(context, _ids, TestActors.PersonOrigin, _time);
      Assert.Equal(ListSaveStatus.Saved, await repository.DeleteAsync(tag.Id, ct));
    }
  }

  private static string UniqueName() => "Tag " + Guid.NewGuid().ToString("N")[..12];

  private Tag NewTag(string name) => Tag.Create(_ids.NewId(), name, TagColor.Green, null, Now, TestPrincipals.Alice);

  private DocumentType NewType(string name) => DocumentType.Create(_ids.NewId(), name, null, Now, TestPrincipals.Alice);

  private async Task<Identity> AddBundleAsync(PostgresTestDatabase database, Identity? typeId, Identity? tagId, CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      long number = await new PostgresDocumentNumberAllocator(context).NextAsync(ct);
      Bundle bundle = Bundle.Create(_ids.NewId(), number, Now, TestPrincipals.Alice);
      bundle.SetDocumentType(typeId);
      context.Bundles.Add(bundle);
      if (tagId is not null)
      {
        context.BundleTags.Add(BundleTag.Create(bundle.Id, tagId, Now, TestPrincipals.Alice));
      }

      await context.SaveChangesAsync(ct);
      return bundle.Id;
    }
  }
}