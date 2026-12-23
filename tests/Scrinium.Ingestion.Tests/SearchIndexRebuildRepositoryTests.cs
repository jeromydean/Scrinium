using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Constants;
using Scrinium.Core.Models;
using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// ADMIN-1: the rebuild row on SQLite. The one-active partial unique index is PostgreSQL only and is covered by
// SearchIndexRebuildStoreTests in tests/Scrinium.Containers.Tests.
public sealed class SearchIndexRebuildRepositoryTests : IDisposable
{
  private const string WorkerA = "worker-a";
  private const string WorkerB = "worker-b";
  private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

  private readonly SqliteTestDatabase _database = new();
  private readonly FakeTimeProvider _time = new(Now);
  private readonly SequentialIdGenerator _ids = new();
  private readonly SearchIndexRebuildRepository _repository;

  public SearchIndexRebuildRepositoryTests()
  {
    _repository = new SearchIndexRebuildRepository(_database.Context, _ids, TestActors.PersonOrigin, _time);
  }

  public void Dispose() => _database.Dispose();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task RequestAsync_NoActiveRebuild_SavesItWithTheActorAndARequestedEvent()
  {
    SearchIndexRebuild? rebuild = await _repository.RequestAsync(2, 1, "5s", Ct);

    Assert.NotNull(rebuild);
    SearchIndexRebuild saved = await GetAsync(rebuild.Id);
    Assert.Equal(
      (SearchIndexRebuildState.Requested, 2, 1, "5s", TestActors.Person.PrincipalId, Now.UtcDateTime),
      (saved.State, saved.Shards, saved.Replicas, saved.RefreshInterval, saved.RequestedBy, saved.RequestedAt));
    OutboxMessage message = Assert.Single(await MessagesAsync());
    Assert.Equal(OutboxMessageTypes.SearchIndexRebuildRequested, message.Type);
    TestActors.AssertRecorded(TestActors.Person, Now, message);
  }

  [Fact]
  public async Task RequestAsync_RebuildAlreadyActive_ReturnsNullAndWritesNothing()
  {
    await _repository.RequestAsync(1, 0, "1s", Ct);

    SearchIndexRebuild? second = await _repository.RequestAsync(1, 0, "1s", Ct);

    Assert.Null(second);
    Assert.Single(await _database.Context.SearchIndexRebuilds.AsNoTracking().ToListAsync(Ct));
    Assert.Single(await MessagesAsync());
  }

  [Fact]
  public async Task RequestAsync_PreviousRebuildEnded_SavesANewOne()
  {
    SearchIndexRebuild first = await RequestAsync();
    await _repository.RequestCancelAsync(first.Id, Ct);

    SearchIndexRebuild? second = await _repository.RequestAsync(1, 0, "1s", Ct);

    Assert.NotNull(second);
    Assert.Equal(second.Id, (await _repository.GetActiveAsync(Ct))?.Id);
  }

  [Fact]
  public async Task ClaimAsync_Unheld_TakesTheLease()
  {
    SearchIndexRebuild requested = await RequestAsync();

    SearchIndexRebuild? claimed = await _repository.ClaimAsync(WorkerA, Lease, Ct);

    Assert.Equal((requested.Id, WorkerA, Now.UtcDateTime + Lease), (claimed?.Id, claimed?.LockedBy, claimed?.LockedUntil));
  }

  [Fact]
  public async Task ClaimAsync_HeldByALiveLease_ReturnsNull()
  {
    await RequestAsync();
    await _repository.ClaimAsync(WorkerA, Lease, Ct);

    Assert.Null(await _repository.ClaimAsync(WorkerB, Lease, Ct));
  }

  [Fact]
  public async Task ClaimAsync_LeaseRanOut_AnotherWorkerTakesItOver()
  {
    await RequestAsync();
    await _repository.ClaimAsync(WorkerA, Lease, Ct);
    _time.Advance(Lease + TimeSpan.FromSeconds(1));

    SearchIndexRebuild? claimed = await _repository.ClaimAsync(WorkerB, Lease, Ct);

    Assert.Equal(WorkerB, claimed?.LockedBy);
  }

  [Fact]
  public async Task ClaimAsync_NoActiveRebuild_ReturnsNull()
  {
    Assert.Null(await _repository.ClaimAsync(WorkerA, Lease, Ct));
  }

  [Fact]
  public async Task LeaseHolderSteps_RequestedToFinishing_RecordTargetTotalsAndProgress()
  {
    SearchIndexRebuild rebuild = await ClaimedAsync();
    Identity lastKey = Identity.FromGuid(new Guid("00000000-0000-4000-8000-000000000123"));

    Assert.True(await _repository.SetTargetAsync(rebuild.Id, WorkerA, "scrinium-20261223090000", Ct));
    Assert.True(await _repository.StartBuildingAsync(rebuild.Id, WorkerA, 40, Ct));
    _time.Advance(TimeSpan.FromSeconds(30));
    SearchIndexRebuild? progress = await _repository.SaveProgressAsync(rebuild.Id, WorkerA, 25, lastKey, Lease, Ct);
    Assert.True(await _repository.StartFinishingAsync(rebuild.Id, WorkerA, Ct));

    SearchIndexRebuild saved = await GetAsync(rebuild.Id);
    Assert.Equal(
      (SearchIndexRebuildState.Finishing, "scrinium-20261223090000", 40L, 25L, lastKey, Now.UtcDateTime, Now.UtcDateTime.AddSeconds(30) + Lease),
      (saved.State, saved.TargetIndex, saved.Total, saved.Done, saved.LastKey, saved.StartedAt, saved.LockedUntil));
    Assert.Equal(25, progress?.Done);
  }

  [Fact]
  public async Task LeaseHolderSteps_AnotherWorker_ChangeNothing()
  {
    SearchIndexRebuild rebuild = await ClaimedAsync();
    Identity lastKey = Identity.FromGuid(Guid.NewGuid());

    Assert.False(await _repository.SetTargetAsync(rebuild.Id, WorkerB, "x-20261223090000", Ct));
    Assert.False(await _repository.StartBuildingAsync(rebuild.Id, WorkerB, 1, Ct));
    Assert.Null(await _repository.SaveProgressAsync(rebuild.Id, WorkerB, 1, lastKey, Lease, Ct));
    Assert.Null(await _repository.RenewAsync(rebuild.Id, WorkerB, Lease, Ct));
    Assert.False(await _repository.FinishAsync(rebuild.Id, WorkerB, SearchIndexRebuildState.Done, null, Ct));

    SearchIndexRebuild saved = await GetAsync(rebuild.Id);
    Assert.Equal((SearchIndexRebuildState.Requested, (string?)null, WorkerA), (saved.State, saved.TargetIndex, saved.LockedBy));
  }

  [Fact]
  public async Task RenewAsync_LeaseRanOut_ReturnsNull()
  {
    SearchIndexRebuild rebuild = await ClaimedAsync();
    _time.Advance(Lease + TimeSpan.FromSeconds(1));

    Assert.Null(await _repository.RenewAsync(rebuild.Id, WorkerA, Lease, Ct));
  }

  [Fact]
  public async Task StartFinishingAsync_NotBuilding_ReturnsFalse()
  {
    SearchIndexRebuild rebuild = await ClaimedAsync();

    Assert.False(await _repository.StartFinishingAsync(rebuild.Id, WorkerA, Ct));
  }

  [Fact]
  public async Task FinishAsync_Failed_EndsItReleasesTheLeaseAndWritesAFinishedEventWithTheError()
  {
    SearchIndexRebuild rebuild = await ClaimedAsync();
    _time.Advance(TimeSpan.FromSeconds(5));

    bool finished = await _repository.FinishAsync(rebuild.Id, WorkerA, SearchIndexRebuildState.Failed, "Index turned red.", Ct);

    Assert.True(finished);
    SearchIndexRebuild saved = await GetAsync(rebuild.Id);
    Assert.Equal(
      (SearchIndexRebuildState.Failed, "Index turned red.", Now.UtcDateTime.AddSeconds(5), (string?)null, (DateTime?)null),
      (saved.State, saved.LastError, saved.FinishedAt, saved.LockedBy, saved.LockedUntil));
    OutboxMessage message = (await MessagesAsync()).Single(m => m.Type == OutboxMessageTypes.SearchIndexRebuildFinished);
    Assert.Contains("Failed", message.Payload, StringComparison.Ordinal);
    Assert.Contains("Index turned red.", message.Payload, StringComparison.Ordinal);
    Assert.Null(await _repository.GetActiveAsync(Ct));
  }

  [Fact]
  public async Task FinishAsync_ActiveOutcome_ThrowsArgumentException()
  {
    SearchIndexRebuild rebuild = await ClaimedAsync();

    await Assert.ThrowsAsync<ArgumentException>(() => _repository.FinishAsync(rebuild.Id, WorkerA, SearchIndexRebuildState.Building, null, Ct));
  }

  [Fact]
  public async Task RequestCancelAsync_RequestedAndUnheld_CancelsAtOnceWithAnEvent()
  {
    SearchIndexRebuild rebuild = await RequestAsync();

    SearchIndexCancelResult result = await _repository.RequestCancelAsync(rebuild.Id, Ct);

    Assert.Equal(SearchIndexCancelResult.Cancelled, result);
    SearchIndexRebuild saved = await GetAsync(rebuild.Id);
    Assert.Equal((SearchIndexRebuildState.Cancelled, true, Now.UtcDateTime), (saved.State, saved.CancelRequested, saved.FinishedAt));
    OutboxMessage message = (await MessagesAsync()).Single(m => m.Type == OutboxMessageTypes.SearchIndexRebuildCancelled);
    TestActors.AssertRecorded(TestActors.Person, Now, message);
  }

  [Fact]
  public async Task RequestCancelAsync_HeldByAWorker_OnlyFlagsItForTheHolder()
  {
    SearchIndexRebuild rebuild = await ClaimedAsync();

    SearchIndexCancelResult result = await _repository.RequestCancelAsync(rebuild.Id, Ct);

    Assert.Equal(SearchIndexCancelResult.CancelRequested, result);
    SearchIndexRebuild saved = await GetAsync(rebuild.Id);
    Assert.Equal((SearchIndexRebuildState.Requested, true), (saved.State, saved.CancelRequested));
    Assert.Single(await MessagesAsync(), m => m.Type == OutboxMessageTypes.SearchIndexRebuildCancelled);
  }

  [Fact]
  public async Task RequestCancelAsync_Ended_ReturnsNotActive()
  {
    SearchIndexRebuild rebuild = await RequestAsync();
    await _repository.RequestCancelAsync(rebuild.Id, Ct);

    Assert.Equal(SearchIndexCancelResult.NotActive, await _repository.RequestCancelAsync(rebuild.Id, Ct));
  }

  [Fact]
  public async Task RequestCancelAsync_UnknownId_ReturnsNotFound()
  {
    Assert.Equal(SearchIndexCancelResult.NotFound, await _repository.RequestCancelAsync(Identity.FromGuid(Guid.NewGuid()), Ct));
  }

  [Fact]
  public async Task ListRecentAsync_SeveralRebuilds_NewestFirst()
  {
    SearchIndexRebuild first = await RequestAsync();
    await _repository.RequestCancelAsync(first.Id, Ct);
    _time.Advance(TimeSpan.FromMinutes(1));
    SearchIndexRebuild second = await RequestAsync();

    IReadOnlyList<SearchIndexRebuild> recent = await _repository.ListRecentAsync(5, Ct);

    Assert.Equal([second.Id, first.Id], recent.Select(r => r.Id));
  }

  [Fact]
  public async Task ListRecentAsync_ZeroCount_ThrowsArgumentOutOfRangeException()
  {
    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _repository.ListRecentAsync(0, Ct));
  }

  private async Task<SearchIndexRebuild> RequestAsync()
  {
    SearchIndexRebuild? rebuild = await _repository.RequestAsync(1, 0, "1s", Ct);
    Assert.NotNull(rebuild);
    return rebuild;
  }

  private async Task<SearchIndexRebuild> ClaimedAsync()
  {
    await RequestAsync();
    SearchIndexRebuild? claimed = await _repository.ClaimAsync(WorkerA, Lease, Ct);
    Assert.NotNull(claimed);
    return claimed;
  }

  private async Task<SearchIndexRebuild> GetAsync(Identity id)
  {
    SearchIndexRebuild? rebuild = await _repository.GetAsync(id, Ct);
    Assert.NotNull(rebuild);
    return rebuild;
  }

  private Task<List<OutboxMessage>> MessagesAsync() => _database.Context.OutboxMessages.AsNoTracking().ToListAsync(Ct);
}