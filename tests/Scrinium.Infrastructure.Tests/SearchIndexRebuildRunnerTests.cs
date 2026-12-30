using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Health;
using Scrinium.Infrastructure.Search;

namespace Scrinium.Infrastructure.Tests;

public class SearchIndexRebuildRunnerTests
{
  private const string Worker = "worker-a";
  private const string Live = "scrinium-20261201080000";
  private const string Target = "scrinium-20261223100000";
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
  private static readonly string Hash = new('a', 64);

  private readonly List<string> _steps = [];
  private readonly List<Bundle> _bundleRows = [];
  private readonly List<Sheet> _sheetRows = [];
  private readonly Dictionary<Identity, SourceFile> _fileRows = new();
  private readonly List<(SearchIndexBatch Batch, IndexTargets Targets)> _writes = [];
  private readonly Mock<ISearchIndexRebuildRepository> _rebuilds = new();
  private readonly Mock<ISearchRebuildSource> _source = new();
  private readonly Mock<ISheetRepository> _sheets = new();
  private readonly Mock<IBundleRepository> _bundles = new();
  private readonly Mock<ISourceFileRepository> _files = new();
  private readonly Mock<ISearchService> _search = new();
  private readonly Mock<ISearchIndexAdmin> _admin = new();
  private readonly Mock<IIndexWriteLock> _writeLock = new();
  private readonly CurrentWork _work = new();
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));
  private SearchIndexRebuild? _row;

  public SearchIndexRebuildRunnerTests()
  {
    _admin.Setup(a => a.AliasName).Returns("scrinium");
    _admin.Setup(a => a.GetLiveIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Live);
    _admin.Setup(a => a.GetHealthAsync(Live, It.IsAny<CancellationToken>())).ReturnsAsync(IndexHealth.Green);
    _admin.Setup(a => a.CreateIndexAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .Callback((string index, int shards, int replicas, string refresh, CancellationToken _) => _steps.Add($"create {index} {shards}/{replicas}/{refresh}"))
      .Returns(Task.CompletedTask);
    _admin.Setup(a => a.UpdateSettingsAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .Callback((string index, int replicas, string refresh, CancellationToken _) => _steps.Add($"settings {index} {replicas}/{refresh}"))
      .Returns(Task.CompletedTask);
    _admin.Setup(a => a.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .Callback((string index, CancellationToken _) => _steps.Add("refresh " + index))
      .Returns(Task.CompletedTask);
    _admin.Setup(a => a.WaitForHealthAsync(It.IsAny<string>(), It.IsAny<IndexHealth>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((string index, IndexHealth atLeast, TimeSpan _, CancellationToken _) =>
      {
        _steps.Add($"wait {index} {atLeast}");
        return atLeast;
      });
    _admin.Setup(a => a.MoveAliasAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .Callback((string? from, string to, CancellationToken _) => _steps.Add($"alias {from}->{to}"))
      .Returns(Task.CompletedTask);
    _admin.Setup(a => a.DeleteIndexAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .Callback((string index, CancellationToken _) => _steps.Add("delete " + index))
      .Returns(Task.CompletedTask);

    _source.Setup(s => s.CountSheetsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _sheetRows.Count);
    _source.Setup(s => s.NextBundleIdsAsync(It.IsAny<Identity?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Identity? after, int count, CancellationToken _) =>
        (IReadOnlyList<Identity>)_bundleRows.Select(b => b.Id).Where(id => after is null || id.Value.CompareTo(after.Value) > 0).OrderBy(id => id.Value).Take(count).ToList());
    _sheets.Setup(r => r.GetKeysInBundlesAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) =>
        (IReadOnlyList<SheetDocumentKey>)_sheetRows.Where(s => ids.Contains(s.BundleId)).Select(s => new SheetDocumentKey(s.BundleId, s.Id)).ToList());
    _sheets.Setup(r => r.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) =>
      {
        _steps.Add("read");
        return (IReadOnlyList<Sheet>)_sheetRows.Where(s => ids.Contains(s.Id)).ToList();
      });
    _sheets.Setup(r => r.CountInBundlesAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) =>
        (IReadOnlyDictionary<Identity, int>)_sheetRows.Where(s => ids.Contains(s.BundleId)).GroupBy(s => s.BundleId).ToDictionary(g => g.Key, g => g.Count()));
    _bundles.Setup(r => r.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) => (IReadOnlyList<Bundle>)_bundleRows.Where(b => ids.Contains(b.Id)).ToList());
    _files.Setup(r => r.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) => (IReadOnlyList<SourceFile>)ids.Where(_fileRows.ContainsKey).Select(id => _fileRows[id]).ToList());
    _files.Setup(r => r.GetMetadataForFilesAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new Dictionary<Identity, IReadOnlyList<SourceFileMetadata>>());
    _search.Setup(s => s.UpdateAsync(It.IsAny<SearchIndexBatch>(), It.IsAny<IndexTargets>(), It.IsAny<CancellationToken>()))
      .Callback((SearchIndexBatch batch, IndexTargets targets, CancellationToken _) =>
      {
        _steps.Add("write " + batch.Sheets.Count);
        _writes.Add((batch, targets));
      })
      .Returns(Task.CompletedTask);
    _writeLock.Setup(l => l.AcquireAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> _, CancellationToken _) =>
      {
        _steps.Add("lock");
        return new Release(_steps);
      });

    // The repository keeps one row and applies the runner's changes to it, like the real one does.
    _rebuilds.Setup(r => r.SetTargetAsync(It.IsAny<Identity>(), Worker, It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .Callback((Identity _, string _, string target, CancellationToken _) => _steps.Add("target " + target))
      .ReturnsAsync(true);
    _rebuilds.Setup(r => r.StartBuildingAsync(It.IsAny<Identity>(), Worker, It.IsAny<long>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Identity _, string _, long total, CancellationToken _) =>
      {
        _steps.Add("building " + total);
        Row.StartBuilding(Target, total, _time.GetUtcNow().UtcDateTime);
        return true;
      });
    _rebuilds.Setup(r => r.RenewAsync(It.IsAny<Identity>(), Worker, It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => Row);
    _rebuilds.Setup(r => r.SaveProgressAsync(It.IsAny<Identity>(), Worker, It.IsAny<long>(), It.IsAny<Identity>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Identity _, string _, long done, Identity lastKey, TimeSpan _, CancellationToken _) =>
      {
        _steps.Add("progress " + done);
        Row.RecordProgress(done, lastKey);
        return Row;
      });
    _rebuilds.Setup(r => r.StartFinishingAsync(It.IsAny<Identity>(), Worker, It.IsAny<CancellationToken>()))
      .ReturnsAsync(() =>
      {
        _steps.Add("finishing");
        Row.StartFinishing();
        return true;
      });
    _rebuilds.Setup(r => r.FinishAsync(It.IsAny<Identity>(), Worker, It.IsAny<SearchIndexRebuildState>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
      .Callback((Identity _, string _, SearchIndexRebuildState outcome, string? _, CancellationToken _) => _steps.Add("finish " + outcome))
      .ReturnsAsync(true);
  }

  private SearchIndexRebuild Row => _row ?? throw new InvalidOperationException("No row yet.");

  [Fact]
  public async Task RunAsync_Requested_CreatesBuildsBackfillsFinishesSwapsAndDeletesTheOldIndexInOrder()
  {
    AddBundleWithSheets(2);
    AddBundleWithSheets(1);
    SearchIndexRebuild rebuild = NewRow();

    SearchIndexRebuildState state = await RunAsync(rebuild);

    Assert.Equal(SearchIndexRebuildState.Done, state);
    Assert.Equal(
      [
        "target " + Target,
        "create " + Target + " 2/0/-1",
        "building 3",
        "lock", "read", "write 3", "release",
        "progress 3",
        "finishing",
        "settings " + Target + " 1/1s",
        "refresh " + Target,
        "wait " + Target + " Green",
        "alias " + Live + "->" + Target,
        "delete " + Live,
        "finish Done",
      ],
      _steps);
  }

  [Fact]
  public async Task RunAsync_Backfill_WritesOnlyTheTargetWithEverySheetOfTheBundles()
  {
    List<Sheet> first = AddBundleWithSheets(2);
    List<Sheet> second = AddBundleWithSheets(1);

    await RunAsync(NewRow());

    (SearchIndexBatch batch, IndexTargets targets) = Assert.Single(_writes);
    Assert.Equal(IndexTargets.Only(Target), targets);
    Assert.Equal(first.Concat(second).Select(s => s.Id.Value).Order(), batch.Sheets.Select(e => e.Sheet.Id.Value).Order());
    Assert.All(batch.Sheets, e => Assert.Equal(e.Sheet.BundleId == first[0].BundleId ? 2 : 1, e.PageCount));
    Assert.Equal(2, batch.Bundles.Count);
    Assert.Equal(first.Select(s => s.Id), batch.Bundles.Single(b => b.BundleId == first[0].BundleId).Sheets.Select(s => s.Sheet.Id));
    Assert.Equal(second.Select(s => s.Id), batch.Bundles.Single(b => b.BundleId == second[0].BundleId).Sheets.Select(s => s.Sheet.Id));
  }

  [Fact]
  public async Task RunAsync_Chunk_LocksItsBundlesOnly()
  {
    Identity bundle = AddBundleWithSheets(2)[0].BundleId;

    await RunAsync(NewRow());

    _writeLock.Verify(l => l.AcquireAsync(It.Is<IReadOnlyCollection<Identity>>(keys => keys.SequenceEqual(new[] { bundle })), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task RunAsync_SheetJoinsBeforeTheLock_IsWrittenAndInTheBundlesEntry()
  {
    Sheet first = AddBundleWithSheets(1)[0];
    Sheet late = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), first.BundleId, 2048, first.SourceFileId, 1, UploadedAt, TestPrincipals.Alice);
    _writeLock.Setup(l => l.AcquireAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() =>
      {
        _sheetRows.Add(late);
        return new Release(_steps);
      });

    await RunAsync(NewRow());

    SearchIndexBatch batch = Assert.Single(_writes).Batch;
    Assert.Equal([first.Id, late.Id], Assert.Single(batch.Bundles).Sheets.Select(s => s.Sheet.Id));
    Assert.Equal(2, batch.Sheets.Count);
  }

  [Fact]
  public async Task RunAsync_ManySheets_WritesChunksOfAtMostTheChunkSizeAndSavesProgressAfterEach()
  {
    for (int i = 0; i < 3; i++)
    {
      AddBundleWithSheets(SearchIndexRebuildRunner.SheetsPerChunk / 2);
    }

    await RunAsync(NewRow());

    Assert.Equal([SearchIndexRebuildRunner.SheetsPerChunk, SearchIndexRebuildRunner.SheetsPerChunk / 2], _writes.Select(w => w.Batch.Sheets.Count));
    Assert.Contains("progress " + SearchIndexRebuildRunner.SheetsPerChunk, _steps);
    Assert.Contains("progress " + (SearchIndexRebuildRunner.SheetsPerChunk * 3 / 2), _steps);
  }

  [Fact]
  public async Task RunAsync_BuildingWithALastKey_ResumesAfterItWithoutCreatingTheIndexAgain()
  {
    List<Identity> bundleIds = [];
    for (int i = 0; i < 3; i++)
    {
      bundleIds.Add(AddBundleWithSheets(1)[0].BundleId);
    }

    bundleIds.Sort((a, b) => a.Value.CompareTo(b.Value));
    SearchIndexRebuild rebuild = NewRow();
    rebuild.StartBuilding(Target, 3, _time.GetUtcNow().UtcDateTime);
    rebuild.RecordProgress(1, bundleIds[0]);

    await RunAsync(rebuild);

    Assert.DoesNotContain(_steps, s => s.StartsWith("create", StringComparison.Ordinal));
    Assert.Equal(bundleIds.Skip(1).Select(id => id.Value).Order(), _writes.SelectMany(w => w.Batch.Sheets).Select(e => e.Sheet.BundleId.Value).Order());
    Assert.Contains("progress 3", _steps);
  }

  [Fact]
  public async Task RunAsync_RequestedWithALeftoverTarget_DeletesItBeforeCreatingANewOne()
  {
    SearchIndexRebuild rebuild = NewRow();
    rebuild.NameTarget("scrinium-20261222000000");

    SearchIndexRebuildState state = await RunAsync(rebuild);

    Assert.Equal(SearchIndexRebuildState.Done, state);
    Assert.Equal(["delete scrinium-20261222000000", "target " + Target, "create " + Target + " 2/0/-1"], _steps.Take(3));
  }

  [Fact]
  public async Task RunAsync_Finishing_SkipsTheBackfillAndSwaps()
  {
    SearchIndexRebuild rebuild = NewRow();
    rebuild.StartBuilding(Target, 0, _time.GetUtcNow().UtcDateTime);
    rebuild.StartFinishing();

    SearchIndexRebuildState state = await RunAsync(rebuild);

    Assert.Equal(SearchIndexRebuildState.Done, state);
    Assert.DoesNotContain(_steps, s => s.StartsWith("lock", StringComparison.Ordinal));
    Assert.Contains("alias " + Live + "->" + Target, _steps);
  }

  [Fact]
  public async Task RunAsync_WriteFails_FailsDeletesTheTargetAndLeavesTheAlias()
  {
    AddBundleWithSheets(1);
    _search.Setup(s => s.UpdateAsync(It.IsAny<SearchIndexBatch>(), It.IsAny<IndexTargets>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("OpenSearch said no."));

    SearchIndexRebuildState state = await RunAsync(NewRow());

    Assert.Equal(SearchIndexRebuildState.Failed, state);
    Assert.Equal(["delete " + Target, "finish Failed"], _steps.TakeLast(2));
    Assert.DoesNotContain(_steps, s => s.StartsWith("alias", StringComparison.Ordinal));
    _rebuilds.Verify(r => r.FinishAsync(It.IsAny<Identity>(), Worker, SearchIndexRebuildState.Failed, "OpenSearch said no.", It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task RunAsync_TargetStaysWorseThanTheLiveIndex_Fails()
  {
    _admin.Setup(a => a.WaitForHealthAsync(It.IsAny<string>(), It.IsAny<IndexHealth>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(IndexHealth.Yellow);

    SearchIndexRebuildState state = await RunAsync(NewRow());

    Assert.Equal(SearchIndexRebuildState.Failed, state);
    Assert.DoesNotContain(_steps, s => s.StartsWith("alias", StringComparison.Ordinal));
    Assert.Contains("delete " + Target, _steps);
  }

  [Fact]
  public async Task RunAsync_CancelledDuringTheBackfill_CancelsDeletesTheTargetAndLeavesTheAlias()
  {
    AddBundleWithSheets(1);
    _rebuilds.Setup(r => r.SaveProgressAsync(It.IsAny<Identity>(), Worker, It.IsAny<long>(), It.IsAny<Identity>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() =>
      {
        Row.RequestCancel();
        return Row;
      });

    SearchIndexRebuildState state = await RunAsync(NewRow());

    Assert.Equal(SearchIndexRebuildState.Cancelled, state);
    Assert.Equal(["delete " + Target, "finish Cancelled"], _steps.TakeLast(2));
    Assert.DoesNotContain(_steps, s => s.StartsWith("alias", StringComparison.Ordinal));
  }

  [Fact]
  public async Task RunAsync_CancelRequestedBeforeItRan_CancelsWithoutCreatingAnything()
  {
    SearchIndexRebuild rebuild = NewRow();
    rebuild.RequestCancel();

    SearchIndexRebuildState state = await RunAsync(rebuild);

    Assert.Equal(SearchIndexRebuildState.Cancelled, state);
    Assert.Equal(["finish Cancelled"], _steps);
  }

  [Fact]
  public async Task RunAsync_LeaseLostDuringTheBackfill_StopsWithoutFinishing()
  {
    AddBundleWithSheets(1);
    _rebuilds.Setup(r => r.SaveProgressAsync(It.IsAny<Identity>(), Worker, It.IsAny<long>(), It.IsAny<Identity>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((SearchIndexRebuild?)null);

    SearchIndexRebuildState state = await RunAsync(NewRow());

    Assert.Equal(SearchIndexRebuildState.Building, state);
    Assert.DoesNotContain(_steps, s => s.StartsWith("finish", StringComparison.Ordinal) || s.StartsWith("delete", StringComparison.Ordinal));
  }

  [Fact]
  public async Task RunAsync_WhileRunning_ShowsTheActivityAndClearsItAfter()
  {
    string? during = null;
    _source.Setup(s => s.CountSheetsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() =>
    {
      during = _work.Describe();
      return 0;
    });

    await RunAsync(NewRow());

    Assert.Equal("Rebuilding the search index", during);
    Assert.Null(_work.Describe());
  }

  [Fact]
  public void Chunk_BundleBiggerThanAChunk_IsAChunkOfItsOwn()
  {
    Identity small = Identity.FromGuid(Guid.NewGuid());
    Identity big = Identity.FromGuid(Guid.NewGuid());
    List<SheetDocumentKey> keys = [new(small, Identity.FromGuid(Guid.NewGuid())), .. Enumerable.Range(0, SearchIndexRebuildRunner.SheetsPerChunk + 1).Select(_ => new SheetDocumentKey(big, Identity.FromGuid(Guid.NewGuid())))];

    IReadOnlyList<IReadOnlyList<Identity>> chunks = SearchIndexRebuildRunner.Chunk([small, big], keys);

    Assert.Equal([[small], [big]], chunks.Select(c => c.ToList()));
  }

  [Fact]
  public void Chunk_EmptyBundles_StayTogether()
  {
    Identity first = Identity.FromGuid(Guid.NewGuid());
    Identity second = Identity.FromGuid(Guid.NewGuid());

    IReadOnlyList<IReadOnlyList<Identity>> chunks = SearchIndexRebuildRunner.Chunk([first, second], []);

    Assert.Equal([first, second], Assert.Single(chunks));
  }

  [Fact]
  public async Task RunAsync_IndexWithThisSecondsNameExists_NamesTheTargetForTheNextFreeSecond()
  {
    _admin.Setup(a => a.IndexExistsAsync(Target, It.IsAny<CancellationToken>())).ReturnsAsync(true);

    await RunAsync(NewRow());

    Assert.Contains("target scrinium-20261223100001", _steps);
    Assert.Contains("create scrinium-20261223100001 2/0/-1", _steps);
  }

  [Fact]
  public async Task RunAsync_EveryNameTaken_FailsWithoutCreatingAnIndex()
  {
    _admin.Setup(a => a.IndexExistsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

    SearchIndexRebuildState state = await RunAsync(NewRow());

    Assert.Equal(SearchIndexRebuildState.Failed, state);
    Assert.DoesNotContain(_steps, s => s.StartsWith("create", StringComparison.Ordinal));
  }

  [Fact]
  public async Task RunAsync_CancelledWhileItsTargetIsAlreadyLive_FinishesDoneAndDeletesNothing()
  {
    // A Worker stopped between moving the alias and saving the end.
    SearchIndexRebuild rebuild = TestRebuilds.InState(SearchIndexRebuildState.Finishing, Target);
    rebuild.RequestCancel();
    _admin.Setup(a => a.GetLiveIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Target);

    SearchIndexRebuildState state = await RunAsync(rebuild);

    Assert.Equal(SearchIndexRebuildState.Done, state);
    Assert.Equal(["finish Done"], _steps);
  }

  [Fact]
  public async Task RunAsync_FailsWhenTheTargetIsTheLiveIndex_KeepsTheLiveIndex()
  {
    SearchIndexRebuild rebuild = TestRebuilds.InState(SearchIndexRebuildState.Building, Target);
    _admin.Setup(a => a.GetLiveIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Target);
    _source.Setup(s => s.NextBundleIdsAsync(It.IsAny<Identity?>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("boom"));

    SearchIndexRebuildState state = await RunAsync(rebuild);

    Assert.Equal(SearchIndexRebuildState.Failed, state);
    Assert.DoesNotContain("delete " + Target, _steps);
  }

  private SearchIndexRebuild NewRow()
  {
    _row = TestRebuilds.InState(SearchIndexRebuildState.Requested);
    return _row;
  }

  private Task<SearchIndexRebuildState> RunAsync(SearchIndexRebuild rebuild)
  {
    _row = rebuild;
    return new SearchIndexRebuildRunner(_rebuilds.Object, _source.Object, _sheets.Object, _bundles.Object, new SheetIndexEntryBuilder(_files.Object, _sheets.Object), _search.Object, _admin.Object, _writeLock.Object, _work, _time, NullLogger<SearchIndexRebuildRunner>.Instance)
      .RunAsync(rebuild, Worker, TestContext.Current.CancellationToken);
  }

  private List<Sheet> AddBundleWithSheets(int count)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), _bundleRows.Count + 1, UploadedAt, TestPrincipals.Alice);
    _bundleRows.Add(bundle);
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", "application/pdf", 1234, Hash, count);
    _fileRows[file.Id] = file;
    List<Sheet> sheets = Enumerable.Range(0, count)
      .Select(i => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, 1024 * (i + 1), file.Id, i, UploadedAt, TestPrincipals.Alice))
      .ToList();
    _sheetRows.AddRange(sheets);
    return sheets;
  }

  private sealed class Release(List<string> steps) : IAsyncDisposable
  {
    public ValueTask DisposeAsync()
    {
      steps.Add("release");
      return ValueTask.CompletedTask;
    }
  }
}