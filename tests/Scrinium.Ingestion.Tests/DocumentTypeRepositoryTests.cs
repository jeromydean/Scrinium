using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Constants;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// POC-5 slice 1: the document type list on SQLite (the shared behaviour is covered by TagRepositoryTests).
public sealed class DocumentTypeRepositoryTests : IDisposable
{
  private static readonly DateTimeOffset Start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly SqliteTestDatabase _database = new();
  private readonly SequentialIdGenerator _ids = new();
  private readonly FakeTimeProvider _time = new(Start);
  private readonly DocumentTypeRepository _repository;
  private long _lastNumber;

  public DocumentTypeRepositoryTests()
  {
    _repository = new DocumentTypeRepository(_database.Context, _ids, TestActors.PersonOrigin, _time);
  }

  public void Dispose() => _database.Dispose();

  [Fact]
  public async Task AddAsync_NewType_StoresItWithADocumentTypeEvent()
  {
    ListSaveStatus status = await _repository.AddAsync(NewType("Contract"), TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.Saved, status);
    OutboxMessage message = await _database.Context.OutboxMessages.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(OutboxMessageTypes.DocumentTypeDefinitionChanged, message.Type);
    TestActors.AssertRecorded(TestActors.Person, Start, message);
  }

  [Fact]
  public async Task AddAsync_NameTakenIgnoringCase_ReturnsDuplicateName()
  {
    await _repository.AddAsync(NewType("Contract"), TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.DuplicateName, await _repository.AddAsync(NewType("CONTRACT"), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task CountUsesAsync_TypeOnBundles_CountsTheirDocuments()
  {
    DocumentType contract = NewType("Contract");
    DocumentType invoice = NewType("Invoice");
    await _repository.AddAsync(contract, TestContext.Current.CancellationToken);
    await _repository.AddAsync(invoice, TestContext.Current.CancellationToken);
    await TypeBundleAsync(contract.Id);
    await TypeBundleAsync(contract.Id);
    await TypeBundleAsync(null);

    IReadOnlyDictionary<Identity, int> uses = await _repository.CountUsesAsync([contract.Id, invoice.Id], TestContext.Current.CancellationToken);

    Assert.Equal(2, uses[contract.Id]);
    Assert.False(uses.ContainsKey(invoice.Id));
  }

  [Fact]
  public async Task DeleteAsync_TypeOnADocument_ReturnsInUseAndKeepsIt()
  {
    DocumentType type = NewType("Contract");
    await _repository.AddAsync(type, TestContext.Current.CancellationToken);
    await TypeBundleAsync(type.Id);

    Assert.Equal(ListSaveStatus.InUse, await _repository.DeleteAsync(type.Id, TestContext.Current.CancellationToken));
    Assert.NotNull(await _repository.GetAsync(type.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task DeleteAsync_UnusedType_RemovesIt()
  {
    DocumentType type = NewType("Contract");
    await _repository.AddAsync(type, TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.Saved, await _repository.DeleteAsync(type.Id, TestContext.Current.CancellationToken));
    Assert.Empty(await _repository.ListAsync(true, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ListAsync_ArchivedType_OnlyWhenAskedFor()
  {
    DocumentType type = NewType("Contract");
    await _repository.AddAsync(type, TestContext.Current.CancellationToken);
    await _repository.ChangeAsync(type.Id, ListChangeAction.Archived, t => t.Archive(Start), TestContext.Current.CancellationToken);

    Assert.Empty(await _repository.ListAsync(false, TestContext.Current.CancellationToken));
    Assert.Single(await _repository.ListAsync(true, TestContext.Current.CancellationToken));
  }

  private DocumentType NewType(string name) => DocumentType.Create(_ids.NewId(), name, null, Start, TestPrincipals.Alice);

  private async Task TypeBundleAsync(Identity? typeId)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, Start, TestPrincipals.Alice);
    bundle.SetDocumentType(typeId);
    _database.Context.Bundles.Add(bundle);
    await _database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();
  }
}