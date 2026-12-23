using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Constants;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// POC-5 slice 1: the tag list on SQLite. The unique key and restrict delete on PostgreSQL are in the container tests.
public sealed class TagRepositoryTests : IDisposable
{
  private static readonly DateTimeOffset Start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly SqliteTestDatabase _database = new();
  private readonly SequentialIdGenerator _ids = new();
  private readonly FakeTimeProvider _time = new(Start);
  private readonly TagRepository _repository;
  private long _lastNumber;

  public TagRepositoryTests()
  {
    _repository = new TagRepository(_database.Context, _ids, TestActors.PersonOrigin, _time);
  }

  public void Dispose() => _database.Dispose();

  [Fact]
  public async Task AddAsync_NewTag_StoresItWithACreatedEventAndTheActor()
  {
    Tag tag = NewTag("Finance");

    ListSaveStatus status = await _repository.AddAsync(tag, TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.Saved, status);
    Assert.Equal("Finance", (await _repository.GetAsync(tag.Id, TestContext.Current.CancellationToken))?.Name);
    OutboxMessage message = await _database.Context.OutboxMessages.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(OutboxMessageTypes.TagDefinitionChanged, message.Type);
    TestActors.AssertRecorded(TestActors.Person, Start, message);
    using (JsonDocument payload = JsonDocument.Parse(message.Payload))
    {
      Assert.Equal("Created", payload.RootElement.GetProperty("action").GetString());
      Assert.Equal(JsonValueKind.Null, payload.RootElement.GetProperty("old").ValueKind);
      Assert.Equal("teal", payload.RootElement.GetProperty("new").GetProperty("color").GetString());
    }
  }

  [Theory]
  [InlineData("finance")]
  [InlineData("FINANCE")]
  [InlineData(" Finance ")]
  public async Task AddAsync_NameTakenIgnoringCase_ReturnsDuplicateNameAndAddsNothing(string name)
  {
    await _repository.AddAsync(NewTag("Finance"), TestContext.Current.CancellationToken);

    ListSaveStatus status = await _repository.AddAsync(NewTag(name), TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.DuplicateName, status);
    Assert.Equal(1, await _database.Context.Tags.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(1, await _database.Context.OutboxMessages.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task AddAsync_NameOfAnArchivedTag_ReturnsDuplicateName()
  {
    Tag archived = NewTag("Finance");
    await _repository.AddAsync(archived, TestContext.Current.CancellationToken);
    await _repository.ChangeAsync(archived.Id, ListChangeAction.Archived, t => t.Archive(Start), TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.DuplicateName, await _repository.AddAsync(NewTag("finance"), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ListAsync_ArchivedTag_IsLeftOutUnlessAskedForAndTheListIsByName()
  {
    Tag zeta = NewTag("zeta");
    Tag alpha = NewTag("Alpha");
    Tag archived = NewTag("Middle");
    foreach (Tag tag in new[] { zeta, alpha, archived })
    {
      await _repository.AddAsync(tag, TestContext.Current.CancellationToken);
    }

    await _repository.ChangeAsync(archived.Id, ListChangeAction.Archived, t => t.Archive(Start), TestContext.Current.CancellationToken);

    Assert.Equal(["Alpha", "zeta"], (await _repository.ListAsync(false, TestContext.Current.CancellationToken)).Select(t => t.Name));
    Assert.Equal(["Alpha", "Middle", "zeta"], (await _repository.ListAsync(true, TestContext.Current.CancellationToken)).Select(t => t.Name));
  }

  [Fact]
  public async Task ChangeAsync_Rename_SavesWithOldAndNewValues()
  {
    Tag tag = NewTag("Finance");
    await _repository.AddAsync(tag, TestContext.Current.CancellationToken);

    (ListSaveStatus status, Tag? changed) = await _repository.ChangeAsync(tag.Id, ListChangeAction.Changed, t => t.Change("Accounts", TagColor.Red, "Ledger"), TestContext.Current.CancellationToken);

    Assert.Equal((ListSaveStatus.Saved, "Accounts"), (status, changed?.Name));
    OutboxMessage message = (await _database.Context.OutboxMessages.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken)).Last();
    using (JsonDocument payload = JsonDocument.Parse(message.Payload))
    {
      Assert.Equal("Changed", payload.RootElement.GetProperty("action").GetString());
      Assert.Equal("Finance", payload.RootElement.GetProperty("old").GetProperty("name").GetString());
      Assert.Equal(("Accounts", "red", "Ledger"), (payload.RootElement.GetProperty("new").GetProperty("name").GetString(), payload.RootElement.GetProperty("new").GetProperty("color").GetString(), payload.RootElement.GetProperty("new").GetProperty("description").GetString()));
    }
  }

  [Fact]
  public async Task ChangeAsync_SameValues_ReturnsUnchangedWithoutAnEvent()
  {
    Tag tag = NewTag("Finance");
    await _repository.AddAsync(tag, TestContext.Current.CancellationToken);

    (ListSaveStatus status, _) = await _repository.ChangeAsync(tag.Id, ListChangeAction.Restored, t => t.Restore(), TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.Unchanged, status);
    Assert.Equal(1, await _database.Context.OutboxMessages.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ChangeAsync_RenameToAnotherTagsName_ReturnsDuplicateNameAndKeepsTheName()
  {
    Tag finance = NewTag("Finance");
    Tag legal = NewTag("Legal");
    await _repository.AddAsync(finance, TestContext.Current.CancellationToken);
    await _repository.AddAsync(legal, TestContext.Current.CancellationToken);

    (ListSaveStatus status, _) = await _repository.ChangeAsync(legal.Id, ListChangeAction.Changed, t => t.Change("FINANCE", t.Color, null), TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.DuplicateName, status);
    Assert.Equal("Legal", (await _repository.GetAsync(legal.Id, TestContext.Current.CancellationToken))?.Name);
  }

  [Fact]
  public async Task ChangeAsync_RenameOnlyTheCaseOfItsOwnName_Saves()
  {
    Tag tag = NewTag("finance");
    await _repository.AddAsync(tag, TestContext.Current.CancellationToken);

    (ListSaveStatus status, Tag? changed) = await _repository.ChangeAsync(tag.Id, ListChangeAction.Changed, t => t.Change("Finance", t.Color, null), TestContext.Current.CancellationToken);

    Assert.Equal((ListSaveStatus.Saved, "Finance"), (status, changed?.Name));
  }

  [Fact]
  public async Task ChangeAsync_UnknownId_ReturnsNotFound()
  {
    (ListSaveStatus status, Tag? tag) = await _repository.ChangeAsync(Identity.FromGuid(Guid.NewGuid()), ListChangeAction.Archived, t => t.Archive(Start), TestContext.Current.CancellationToken);

    Assert.Equal((ListSaveStatus.NotFound, (Tag?)null), (status, tag));
  }

  [Fact]
  public async Task ArchiveAndRestore_Tag_WriteTheirEvents()
  {
    Tag tag = NewTag("Finance");
    await _repository.AddAsync(tag, TestContext.Current.CancellationToken);

    await _repository.ChangeAsync(tag.Id, ListChangeAction.Archived, t => t.Archive(Start), TestContext.Current.CancellationToken);
    bool archived = (await _repository.GetAsync(tag.Id, TestContext.Current.CancellationToken))?.IsArchived == true;
    await _repository.ChangeAsync(tag.Id, ListChangeAction.Restored, t => t.Restore(), TestContext.Current.CancellationToken);

    Assert.True(archived);
    Assert.False((await _repository.GetAsync(tag.Id, TestContext.Current.CancellationToken))?.IsArchived);
    Assert.Equal(3, await _database.Context.OutboxMessages.CountAsync(m => m.Type == OutboxMessageTypes.TagDefinitionChanged, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task CountUsesAsync_TagsOnBundles_CountsEachTagsDocumentsAndLeavesOutUnusedOnes()
  {
    Tag used = NewTag("Used");
    Tag unused = NewTag("Unused");
    await _repository.AddAsync(used, TestContext.Current.CancellationToken);
    await _repository.AddAsync(unused, TestContext.Current.CancellationToken);
    await TagBundleAsync(used.Id);
    await TagBundleAsync(used.Id);

    IReadOnlyDictionary<Identity, int> uses = await _repository.CountUsesAsync([used.Id, unused.Id], TestContext.Current.CancellationToken);

    Assert.Equal(2, uses[used.Id]);
    Assert.False(uses.ContainsKey(unused.Id));
    Assert.Empty(await _repository.CountUsesAsync([], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task DeleteAsync_UnusedTag_RemovesItWithADeletedEvent()
  {
    Tag tag = NewTag("Finance");
    await _repository.AddAsync(tag, TestContext.Current.CancellationToken);

    ListSaveStatus status = await _repository.DeleteAsync(tag.Id, TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.Saved, status);
    Assert.Null(await _repository.GetAsync(tag.Id, TestContext.Current.CancellationToken));
    OutboxMessage message = (await _database.Context.OutboxMessages.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken)).Last();
    Assert.Contains("\"action\":\"Deleted\"", message.Payload, StringComparison.Ordinal);
  }

  [Fact]
  public async Task DeleteAsync_TagOnADocument_ReturnsInUseAndKeepsIt()
  {
    Tag tag = NewTag("Finance");
    await _repository.AddAsync(tag, TestContext.Current.CancellationToken);
    await TagBundleAsync(tag.Id);

    ListSaveStatus status = await _repository.DeleteAsync(tag.Id, TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.InUse, status);
    Assert.NotNull(await _repository.GetAsync(tag.Id, TestContext.Current.CancellationToken));
    Assert.Equal(1, await _database.Context.OutboxMessages.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task DeleteAsync_UnknownId_ReturnsNotFound()
  {
    Assert.Equal(ListSaveStatus.NotFound, await _repository.DeleteAsync(Identity.FromGuid(Guid.NewGuid()), TestContext.Current.CancellationToken));
  }

  private Tag NewTag(string name) => Tag.Create(_ids.NewId(), name, TagColor.Teal, null, Start, TestPrincipals.Alice);

  private async Task TagBundleAsync(Identity tagId)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, Start, TestPrincipals.Alice);
    _database.Context.Bundles.Add(bundle);
    _database.Context.BundleTags.Add(BundleTag.Create(bundle.Id, tagId, Start, TestPrincipals.Alice));
    await _database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();
  }
}