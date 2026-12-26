using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Constants;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// WORK-1: the shared status list and the statuses of a document type, on SQLite.
public sealed class StatusRepositoryTests : IDisposable
{
  private static readonly DateTimeOffset Start = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

  private readonly SqliteTestDatabase _database = new();
  private readonly SequentialIdGenerator _ids = new();
  private readonly FakeTimeProvider _time = new(Start);
  private readonly StatusRepository _repository;
  private readonly DocumentTypeRepository _types;

  public StatusRepositoryTests()
  {
    _repository = new StatusRepository(Db, _ids, TestActors.PersonOrigin, _time);
    _types = new DocumentTypeRepository(Db, _ids, TestActors.PersonOrigin, _time);
  }

  private ScriniumDbContext Db => _database.Context;

  public void Dispose() => _database.Dispose();

  [Fact]
  public async Task AddAsync_NewStatus_StoresItWithAnEventAndRefusesTheSameName()
  {
    Status status = await AddAsync("Received");

    OutboxMessage message = await Db.OutboxMessages.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(OutboxMessageTypes.StatusDefinitionChanged, message.Type);
    TestActors.AssertRecorded(TestActors.Person, Start, message);
    Assert.Equal(StatusCategory.New, (await _repository.GetAsync(status.Id, TestContext.Current.CancellationToken))?.Category);
    Assert.Equal(ListSaveStatus.DuplicateName, await _repository.AddAsync(NewStatus("RECEIVED"), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task SetStatuses_OnAType_KeepsTheirOrderThroughSavesAndReorders()
  {
    Status received = await AddAsync("Received");
    Status paid = await AddAsync("Paid");
    Status rejected = await AddAsync("Rejected");
    DocumentType type = DocumentType.Create(_ids.NewId(), "Invoice", null, Start, TestPrincipals.Alice);
    type.SetStatuses([received.Id, paid.Id]);
    await _types.AddAsync(type, TestContext.Current.CancellationToken);

    (ListSaveStatus saved, _) = await _types.ChangeAsync(type.Id, ListChangeAction.Changed, t => t.SetStatuses([rejected.Id, received.Id]), TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    Assert.Equal(ListSaveStatus.Saved, saved);
    Assert.Equal([rejected.Id, received.Id], (await _types.GetAsync(type.Id, TestContext.Current.CancellationToken))?.StatusIds);
    Assert.Equal([rejected.Id, received.Id], Assert.Single(await _types.ListAsync(false, TestContext.Current.CancellationToken)).StatusIds);
    Assert.Equal(["Rejected", "Received"], (await _repository.ListForTypeAsync(type.Id, TestContext.Current.CancellationToken)).Select(s => s.Name));
    Assert.Empty(await _repository.ListForTypeAsync(null, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ChangeAsync_SameStatusesInTheSameOrder_IsUnchanged()
  {
    Status received = await AddAsync("Received");
    DocumentType type = DocumentType.Create(_ids.NewId(), "Invoice", null, Start, TestPrincipals.Alice);
    type.SetStatuses([received.Id]);
    await _types.AddAsync(type, TestContext.Current.CancellationToken);

    (ListSaveStatus saved, _) = await _types.ChangeAsync(type.Id, ListChangeAction.Changed, t => t.SetStatuses([received.Id]), TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.Unchanged, saved);
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public async Task DeleteAsync_StatusOnADocumentOrAType_ReturnsInUseAndCountsBoth(bool onDocument)
  {
    Status status = await AddAsync("Received");
    if (onDocument)
    {
      Bundle bundle = Bundle.Create(_ids.NewId(), 1, Start, TestPrincipals.Alice);
      bundle.SetDocumentType(null, status.Id);
      Db.Bundles.Add(bundle);
      await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
    else
    {
      DocumentType type = DocumentType.Create(_ids.NewId(), "Invoice", null, Start, TestPrincipals.Alice);
      type.SetStatuses([status.Id]);
      await _types.AddAsync(type, TestContext.Current.CancellationToken);
    }

    Assert.Equal(ListSaveStatus.InUse, await _repository.DeleteAsync(status.Id, TestContext.Current.CancellationToken));
    int documents = (await _repository.CountUsesAsync([status.Id], TestContext.Current.CancellationToken)).GetValueOrDefault(status.Id);
    int types = (await _repository.CountTypesAsync([status.Id], TestContext.Current.CancellationToken)).GetValueOrDefault(status.Id);
    Assert.Equal(onDocument ? (1, 0) : (0, 1), (documents, types));
  }

  [Fact]
  public async Task DeleteAsync_UnusedStatus_RemovesIt()
  {
    Status status = await AddAsync("Received");

    Assert.Equal(ListSaveStatus.Saved, await _repository.DeleteAsync(status.Id, TestContext.Current.CancellationToken));
    Assert.Empty(await _repository.ListAsync(true, TestContext.Current.CancellationToken));
  }

  private Status NewStatus(string name) => Status.Create(_ids.NewId(), name, StatusCategory.New, null, Start, TestPrincipals.Alice);

  private async Task<Status> AddAsync(string name)
  {
    Status status = NewStatus(name);
    Assert.Equal(ListSaveStatus.Saved, await _repository.AddAsync(status, TestContext.Current.CancellationToken));
    return status;
  }
}