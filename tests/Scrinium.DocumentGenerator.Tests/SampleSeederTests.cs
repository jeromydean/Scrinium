using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class SampleSeederTests : IDisposable
{
  // Documents 1 to 10 are text files in groups 1-3, 4-6 and 7-8 plus singles; document 11 is the first scan.
  private const int Count = 10;

  private static readonly Uri Api = new("http://scrinium.test/");

  private readonly FakeScriniumApi _api = new();
  private readonly InMemorySeedProgressStore _store = new();
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
  private readonly StringWriter _output = new();
  private readonly RecordingUploadDateStore _dates;

  public SampleSeederTests()
  {
    _dates = new RecordingUploadDateStore(_api);
  }

  [Fact]
  public async Task RunAsync_Upload_SendsTheFileAsMultipartWithItsContentType()
  {
    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Equal(0, exit);
    Assert.Equal(Count, _api.Uploads.Count);
    foreach (FakeScriniumApi.Upload upload in _api.Uploads)
    {
      SampleDocument document = Assert.Single(SampleCorpus.Enumerate(1, Count), d => d.FileName == upload.FileName);
      Assert.Equal(document.ContentType, upload.ContentType);
      Assert.Equal(SampleWriter.Bytes(document).Length, upload.Length);
    }
  }

  [Fact]
  public async Task RunAsync_GroupDocuments_AppendToTheBundleOfTheGroupsFirstUpload()
  {
    await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    foreach (SampleDocument document in SampleCorpus.Enumerate(1, Count))
    {
      FakeScriniumApi.Upload upload = UploadOf(document);
      if (document.CreatesBundle)
      {
        Assert.Null(upload.AppendedTo);
      }
      else
      {
        Assert.Equal(UploadOf(SampleCorpus.Document(1, document.Group)).BundleId, upload.AppendedTo);
      }
    }
  }

  [Fact]
  public async Task RunAsync_EachDocument_UsesItsUploadersToken()
  {
    await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    foreach (SampleDocument document in SampleCorpus.Enumerate(1, Count))
    {
      string expected = document.Uploader == SampleUploader.Admin ? FixedTokenSource.AdminToken : FixedTokenSource.UserToken;
      Assert.Equal(expected, UploadOf(document).Token);
    }

    Assert.Contains(_api.Uploads, u => u.Token == FixedTokenSource.AdminToken);
    Assert.Contains(_api.Uploads, u => u.Token == FixedTokenSource.UserToken);
  }

  [Fact]
  public async Task RunAsync_SlowJobs_NeverExceedMaxInFlight()
  {
    _api.PollsBeforeReady = 5;

    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count, MaxInFlight = 2 });

    Assert.Equal(0, exit);
    Assert.Equal(Count, _api.Uploads.Count);
    Assert.InRange(_api.MaxInFlight, 1, 2);
  }

  [Fact]
  public async Task RunAsync_MoreFinishedJobsThanOneBatch_AreAllCollectedByOnePoll()
  {
    const int jobs = (SampleSeeder.PollBatch * 2) + 10;
    CancellationToken ct = TestContext.Current.CancellationToken;
    ResumeFastSetAfter(100);
    _api.PollsBeforeReady = 0;

    using (HttpClient client = new(_api, disposeHandler: false) { BaseAddress = Api })
    {
      SampleSeeder seeder = new(client, new FixedTokenSource(), _store, _dates, _time, _output);
      Task<int> run = seeder.RunAsync(new SeedOptions { SpreadDays = 0, Count = 100 + jobs, Fast = true }, ct);
      await WaitUntilAsync(() => _store.Current?.LastNumber == 100 + jobs);

      // The clock moves once, so only one poll can happen.
      _time.Advance(SampleSeeder.PollInterval);

      Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(10), ct));
    }

    Assert.Equal(jobs, _api.StatusRequests.Count);
  }

  [Theory]
  [InlineData(1)]
  [InlineData(7)]
  public async Task RunAsync_Uploads_SendsThatManyAtOnce(int uploads)
  {
    TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    // A group's later documents wait for its first one, so start where enough documents each make a bundle.
    int before = Enumerable.Range(100, 10_000).First(n =>
      Enumerable.Range(n + 1, uploads + 1).All(number => SampleCorpus.Document(1, number, fast: true).CreatesBundle));
    ResumeFastSetAfter(before);
    _api.UploadGate = gate.Task;

    Task<int> run = RunAsync(new SeedOptions { SpreadDays = 0, Count = before + uploads + 1, Fast = true, Uploads = uploads });
    await WaitUntilAsync(() => _api.Uploading >= uploads);
    await Task.Delay(50, TestContext.Current.CancellationToken);
    int sent = _api.Uploading;
    gate.SetResult();

    Assert.Equal(0, await run);
    Assert.Equal(uploads, sent);
  }

  [Fact]
  public async Task RunAsync_ReadyJob_IsNotPolledAgain()
  {
    _api.PollsBeforeReady = 2;

    await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.All(_api.Uploads, upload => Assert.Equal(3, _api.StatusRequests.Count(id => id == upload.JobId)));
  }

  [Fact]
  public async Task RunAsync_FailedJob_IsCountedAndPrintedAndTheRunGoesOnToExitOne()
  {
    string failing = SampleCorpus.Document(1, 5).FileName;
    _api.Fails = name => name == failing;

    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Equal(1, exit);
    Assert.Equal(Count, _api.Uploads.Count);
    Assert.Contains("FAILED document 5 (" + failing + "): Text extraction failed", Output, StringComparison.Ordinal);
    Assert.Contains("Ready 9, Failed 1", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_RefusedUpload_StopsWithExitOne()
  {
    string refused = SampleCorpus.Document(1, 9).FileName;
    _api.Refuses = name => name == refused;

    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Equal(1, exit);
    Assert.Contains("FAILED upload of document 9", Output, StringComparison.Ordinal);
    Assert.DoesNotContain(_api.Uploads, u => u.FileName == refused);
    Assert.True(_store.Current?.LastNumber < 9);
  }

  [Fact]
  public async Task RunAsync_AcceptedUploads_RecordProgressInOrder()
  {
    await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.NotEmpty(_store.Saves);
    Assert.Equal(_store.Saves.Select(s => s.LastNumber).Order(), _store.Saves.Select(s => s.LastNumber));
    SeedProgress last = _store.Saves[^1];
    Assert.Equal(Count, last.LastNumber);
    Assert.Equal(SampleCorpus.Enumerate(1, Count).Count(d => d.CreatesBundle), last.Bundles);
    Assert.Equal(UploadOf(SampleCorpus.Document(1, 1)).BundleId, last.FirstBundleId);
  }

  [Fact]
  public async Task RunAsync_PartialProgress_ResumesAfterItAndAppendsToTheOpenGroup()
  {
    Guid first = Guid.NewGuid();
    Guid open = Guid.NewGuid();
    _api.AddBundle(first);
    _api.AddBundle(open);
    _api.PreexistingMarkers = 2;
    _store.Current = new SeedProgress(1, 0, 4, 2, first, 4, open);

    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Equal(0, exit);
    Assert.Equal(
      Enumerable.Range(5, Count - 4).Select(n => SampleCorpus.Document(1, n).FileName).Order(StringComparer.Ordinal),
      _api.Uploads.Select(u => u.FileName).Order(StringComparer.Ordinal));
    Assert.Equal(open, UploadOf(SampleCorpus.Document(1, 5)).AppendedTo);
    Assert.Contains("Resuming after document 4.", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_ProgressReachingTheCount_SaysAlreadyLoadedWithoutUploading()
  {
    Guid first = Guid.NewGuid();
    _api.AddBundle(first);
    _store.Current = new SeedProgress(1, 0, Count, 8, first, 10, Guid.NewGuid());

    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Equal(0, exit);
    Assert.Empty(_api.Uploads);
    Assert.Contains("already loaded", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_FastRun_RecordsFastInTheProgress()
  {
    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count, Fast = true });

    Assert.Equal(0, exit);
    Assert.All(_store.Saves, s => Assert.True(s.Fast));
  }

  [Fact]
  public async Task RunAsync_FastRunAfterAMixedRun_IsRefusedWithoutUploading()
  {
    Guid first = Guid.NewGuid();
    _api.AddBundle(first);
    _store.Current = new SeedProgress(1, 0, 4, 2, first, 4, Guid.NewGuid());

    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count, Fast = true });

    Assert.Equal(1, exit);
    Assert.Empty(_api.Uploads);
    Assert.Contains("made with scan share 0, not -Fast", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_StaleProgress_StartsAgainFromDocumentOne()
  {
    _store.Current = new SeedProgress(1, 0, 6, 2, Guid.NewGuid(), 4, Guid.NewGuid());

    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Equal(0, exit);
    Assert.Equal(Count, _api.Uploads.Count);
    Assert.Contains("stale", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_SampleDocumentsWithoutProgress_ExitsOneWithoutUploading()
  {
    _api.PreexistingMarkers = 3;

    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Equal(1, exit);
    Assert.Empty(_api.Uploads);
    Assert.Contains("pass -Force", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_SampleDocumentsWithoutProgressAndForce_LoadsTheSetBesideThem()
  {
    _api.PreexistingMarkers = 3;

    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count, Force = true });

    Assert.Equal(0, exit);
    Assert.Equal(Count, _api.Uploads.Count);
  }

  [Fact]
  public async Task RunAsync_JobsThatNeverFinish_StopAtTheStallTimeout()
  {
    _api.PollsBeforeReady = int.MaxValue;

    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count, StallTimeout = TimeSpan.FromSeconds(30) });

    Assert.Equal(1, exit);
    Assert.Contains("no job finished for 0:00:30", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_IndexCountMismatch_ExitsOne()
  {
    _api.IndexOffset = -1;

    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Equal(1, exit);
    Assert.Contains("The index counts", Output, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData(1, 0)]
  [InlineData(0, 0)]
  [InlineData(2, 1)]
  [InlineData(-1, 1)]
  public async Task RunAsync_ResumeAfterUploadsCutShort_AllowsOnlyTheirBundlesTwice(int madeTwice, int expectedExit)
  {
    // Documents 1 to 6 (bundles 1 and 4) were recorded; 7 (creates a bundle) and 8 (appends) were started.
    Guid first = Guid.NewGuid();
    Guid open = Guid.NewGuid();
    _api.AddBundle(first);
    _api.AddBundle(open);
    _api.PreexistingMarkers = 2 + madeTwice;
    _store.Current = new SeedProgress(1, 0, 6, 2, first, 4, open, Started: 8);

    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Equal(expectedExit, exit);
    Assert.Equal(madeTwice == 1, Output.Contains("1 bundle(s) were made twice", StringComparison.Ordinal));
  }

  [Fact]
  public async Task RunAsync_ResumedForcedRun_CountsTheBundlesIndexedBeforeIt()
  {
    Guid first = Guid.NewGuid();
    Guid open = Guid.NewGuid();
    _api.AddBundle(first);
    _api.AddBundle(open);
    _api.PreexistingMarkers = 5 + 2;
    _store.Current = new SeedProgress(1, 0, 6, 2, first, 4, open, Started: 6, Baseline: 5);

    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Equal(0, exit);
  }

  [Fact]
  public async Task RunAsync_ForcedRun_RecordsTheBaselineAndTheStartedUploads()
  {
    _api.PreexistingMarkers = 3;

    await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count, Force = true });

    Assert.All(_store.Saves, save => Assert.Equal(3, save.Baseline));
    Assert.All(_store.Saves, save => Assert.InRange(save.Started, save.LastNumber, Count));
    Assert.Contains(_store.Saves, save => save.Started > save.LastNumber);
  }

  [Fact]
  public async Task RunAsync_Success_PrintsTheSummary()
  {
    int bundles = SampleCorpus.Enumerate(1, Count).Count(d => d.CreatesBundle);

    await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Contains("Uploaded 10, Ready 10, Failed 0, Bundles " + bundles + ", indexed " + bundles + ",", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_Success_ReportsSourceFilesBundlesAndSheets()
  {
    long sheets = SampleCorpus.Enumerate(1, Count).Sum(d => (long)d.PageCount);

    await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Contains(", " + sheets + " sheets in ", Output, StringComparison.Ordinal);
    Assert.Matches(@"\d+ source files/min \(\d+ bundles/min, \d+ sheets/min\)", Output);
    Assert.DoesNotContain("docs/min", Output, StringComparison.Ordinal);
    Assert.DoesNotContain("pages", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_SlowJobs_ReportsProgressInSourceFiles()
  {
    _api.PollsBeforeReady = 40;

    await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Contains("source files: uploaded 10/10, ready 0, failed 0, in flight 10, 0 source files/min (0 bundles/min, 0 sheets/min), ETA ?", Output, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData(0, "under 1 min")]
  [InlineData(59, "under 1 min")]
  [InlineData(60, "1 min")]
  [InlineData(2799, "46 min")]
  [InlineData(3600, "1 h 00 min")]
  [InlineData(90300, "25 h 05 min")]
  public void DescribeRemaining_AnyTime_NamesItsUnits(int seconds, string expected)
  {
    Assert.Equal(expected, SampleSeeder.DescribeRemaining(TimeSpan.FromSeconds(seconds)));
  }

  [Fact]
  public async Task RunAsync_EmptyLists_CreatesEveryTypeTagAndAccessTagOnce()
  {
    await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    IEnumerable<string> expected = [.. SampleWork.Statuses.Select(s => s.Name), .. SampleLabels.TypeNames, .. SampleLabels.Tags.Select(t => t.Name), "finance", "Finance review", "engineering", "Engineering review",
      "legal", "Contract review", "clinical", "Clinical review", "claims", "Claims processing", "auditors", "External audit"];
    Assert.Equal(expected, _api.Created);
    Assert.Equal(SampleLabels.AccessTags.Count, _api.AccessTagBodies.Count);
    using (JsonDocument body = JsonDocument.Parse(_api.AccessTagBodies[0]))
    {
      JsonElement grant = Assert.Single(body.RootElement.GetProperty("grants").EnumerateArray().ToList());
      Assert.Equal("write", grant.GetProperty("level").GetString());
      Assert.Equal(grant.GetProperty("groupId").GetGuid(), Assert.Single(body.RootElement.GetProperty("removedBy").EnumerateArray().ToList()).GetGuid());
    }
  }

  [Fact]
  public async Task RunAsync_AccessTags_SendEveryGrantAndDelegation()
  {
    Dictionary<string, Guid> groups = SampleGroups.All.ToDictionary(g => g.Name, g => _api.AddGroup(g.Name));

    await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Equal(SampleLabels.AccessTags.Count, _api.AccessTagBodies.Count);
    foreach ((SampleAccessTag wanted, string sent) in SampleLabels.AccessTags.Zip(_api.AccessTagBodies))
    {
      using (JsonDocument body = JsonDocument.Parse(sent))
      {
        JsonElement root = body.RootElement;
        Assert.Equal(wanted.Name, root.GetProperty("name").GetString());
        Assert.Equal(
          wanted.Grants.Select(g => (groups[g.Group.Name], (string?)g.Level, g.KeepReadAfterHandOff)),
          root.GetProperty("grants").EnumerateArray().Select(g => (g.GetProperty("groupId").GetGuid(), g.GetProperty("level").GetString(), g.GetProperty("keepReadAfterHandOff").GetBoolean())));
        Assert.Equal(wanted.AddedBy.Select(g => groups[g.Name]), root.GetProperty("addedBy").EnumerateArray().Select(g => g.GetGuid()));
        Assert.Equal(wanted.RemovedBy.Select(g => groups[g.Name]), root.GetProperty("removedBy").EnumerateArray().Select(g => g.GetGuid()));
      }
    }
  }

  [Fact]
  public async Task RunAsync_ExistingListsAndGroups_AreReused()
  {
    Guid finance = _api.AddGroup("finance");
    _api.AddGroup("engineering");
    foreach (string type in SampleLabels.TypeNames)
    {
      _api.AddType(type.ToUpperInvariant());
    }

    foreach (SampleTag tag in SampleLabels.Tags)
    {
      _api.AddTag(tag.Name, "tag");
    }

    foreach (SampleAccessTag tag in SampleLabels.AccessTags.Where(t => t.Name != "Finance review"))
    {
      _api.AddTag(tag.Name, "access");
    }

    Assert.Equal(0, await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count }));

    IEnumerable<string> expected = [.. SampleWork.Statuses.Select(s => s.Name), "Finance review", "legal", "clinical", "claims"];
    Assert.Equal(expected, _api.Created);
    Assert.Contains(finance.ToString(), Assert.Single(_api.AccessTagBodies), StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_NewBundles_GetTheirStatusAssigneeAndDatesFromTheirUploader()
  {
    const int count = 60;

    Assert.Equal(0, await RunAsync(new SeedOptions { SpreadDays = 0, Count = count }));

    DateOnly today = new(2026, 12, 1);
    int statuses = 0;
    foreach (SampleDocument document in SampleCorpus.Enumerate(1, count).Where(d => d.CreatesBundle))
    {
      SampleWorkSet expected = SampleWork.For(1, document, SampleLabels.For(1, document), today);
      JsonElement sent = _api.WorkOf(UploadOf(document).BundleId) ?? throw new InvalidOperationException("Nothing was set.");
      Assert.Equal(expected.DocumentDate, Day(sent, "documentDate"));
      Assert.Equal(expected.DueDate, Day(sent, "dueDate"));
      Assert.Equal(expected.ExpiresDate, Day(sent, "expiresDate"));
      Assert.Equal(expected.StatusName, sent.TryGetProperty("statusId", out JsonElement status) ? _api.StatusName(status.GetGuid()) : null);
      Assert.Equal(expected.Assignee, sent.TryGetProperty("assignedToId", out JsonElement assignee) ? NameOf(assignee.GetGuid()) : null);
      statuses += expected.StatusName is null ? 0 : 1;
    }

    Assert.True(statuses > 0);
  }

  [Fact]
  public async Task RunAsync_SettingValuesFailsOnce_IsTriedAgainWithoutASecondUpload()
  {
    _api.WorkOutages = 1;

    Assert.Equal(0, await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count }));

    Assert.Equal(Count, _api.Uploads.Count);
    Assert.All(_api.Uploads.Where(u => u.CreatedBundle), u => Assert.NotNull(_api.WorkOf(u.BundleId)));
  }

  [Fact]
  public async Task RunAsync_ValuesRefused_StopsWithTheReason()
  {
    _api.WorkRefusal = "The database is read-only.";

    Assert.Equal(1, await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count }));

    Assert.Contains("The database is read-only.", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_ExistingTypesWithoutStatuses_LoadsWithoutThemAndSaysSo()
  {
    _api.AddType("Invoice");

    Assert.Equal(0, await RunAsync(new SeedOptions { SpreadDays = 0, Count = 60 }));

    Assert.Contains("The document type 'Invoice' lacks some of the sample statuses", Output, StringComparison.Ordinal);
    Assert.All(
      _api.Uploads.Where(u => u.CreatedBundle && _api.TypeName(u.TypeId) == "Invoice"),
      u => Assert.False(_api.WorkOf(u.BundleId)?.TryGetProperty("statusId", out _)));
  }

  private static DateOnly? Day(JsonElement body, string field) => body.TryGetProperty(field, out JsonElement value) ? value.Deserialize<DateOnly>() : null;

  private string? NameOf(Guid principalId) =>
    principalId == FakeScriniumApi.PrincipalOf(FixedTokenSource.AdminToken) ? SampleWork.Admin
      : principalId == FakeScriniumApi.PrincipalOf(FixedTokenSource.UserToken) ? SampleWork.User : _api.GroupName(principalId);

  [Fact]
  public async Task RunAsync_ArchivedOrOtherKindOfName_IsReportedAndLeftOut()
  {
    Guid archivedType = _api.AddType("Report", archived: true);
    Guid otherKind = _api.AddTag("Urgent", "access");
    Guid notAccess = _api.AddTag("Finance review", "tag");

    int exit = await RunAsync(new SeedOptions { SpreadDays = 0, Count = 60 });

    Assert.Equal(0, exit);
    Assert.Contains("The document type 'Report' is archived", Output, StringComparison.Ordinal);
    Assert.Contains("'Urgent' is an Access tag here, not a Tag", Output, StringComparison.Ordinal);
    Assert.Contains("'Finance review' is a Tag here, not an Access tag", Output, StringComparison.Ordinal);
    Assert.DoesNotContain(_api.Uploads, u => u.TypeId == archivedType || u.TagIds.Contains(otherKind) || u.TagIds.Contains(notAccess));
    Assert.DoesNotContain("Report", _api.Created);
  }

  [Fact]
  public async Task RunAsync_Labels_GoOnlyOnTheDocumentThatMakesTheBundle()
  {
    const int count = 30;

    await RunAsync(new SeedOptions { SpreadDays = 0, Count = count });

    foreach (SampleDocument document in SampleCorpus.Enumerate(1, count))
    {
      FakeScriniumApi.Upload upload = UploadOf(document);
      SampleLabelSet labels = document.CreatesBundle ? SampleLabels.For(1, document) : new SampleLabelSet(null, [], []);
      Assert.Equal(labels.TypeName, _api.TypeName(upload.TypeId));
      Assert.Equal([.. labels.TagNames, .. labels.AccessTagNames], upload.TagIds.Select(_api.TagName));
    }

    Assert.Contains(_api.Uploads, u => u.TypeId is not null && u.TagIds.Count > 0);
  }

  [Fact]
  public async Task RunAsync_NoSpread_WritesNoDatesAndAsksForNoRebuild()
  {
    await RunAsync(new SeedOptions { SpreadDays = 0, Count = Count });

    Assert.Empty(_api.Log);
  }

  [Fact]
  public async Task RunAsync_Spread_WritesTheDatesOfReadyJobsThenRebuildsOnce()
  {
    string failing = SampleCorpus.Document(1, 5).FileName;
    _api.Fails = name => name == failing;

    await RunAsync(new SeedOptions { Count = Count });

    Assert.Equal(["dates", "rebuild", "rebuilt"], _api.Log);
    Dictionary<Guid, DateTimeOffset> written = _dates.Batches.SelectMany(b => b).ToDictionary(c => c.JobId, c => c.UploadedAt);
    Assert.Equal(_api.Uploads.Where(u => u.FileName != failing).Select(u => u.JobId).Order(), written.Keys.Order());
    foreach (SampleDocument document in SampleCorpus.Enumerate(1, Count).Where(d => d.FileName != failing && !d.CreatesBundle))
    {
      TimeSpan after = written[UploadOf(document).JobId] - written[UploadOf(SampleCorpus.Document(1, document.Group)).JobId];
      Assert.InRange(after, TimeSpan.FromTicks(1), TimeSpan.FromDays(SampleUploadDate.MaxFollowDays));
    }

    Assert.False(_store.Current?.DatesUnfinished);
    Assert.Equal(SeedOptions.DefaultSpreadDays, _store.Current?.SpreadDays);
  }

  [Fact]
  public async Task RunAsync_ManyUploads_WritesDatesInBatches()
  {
    ResumeFastSetAfter(100, SeedOptions.DefaultSpreadDays);

    Assert.Equal(0, await RunAsync(new SeedOptions { Count = 100 + SampleSeeder.DateBatch + 50, Fast = true, Uploads = 16 }));

    Assert.All(_dates.Batches, b => Assert.InRange(b.Count, 1, SampleSeeder.DateBatch));
    Assert.Equal(SampleSeeder.DateBatch + 50, _dates.Batches.Sum(b => b.Count));
    Assert.True(_dates.Batches.Count > 1);
    Assert.Equal(1, _api.Log.Count(l => l == "rebuild"));
  }

  [Fact]
  public async Task RunAsync_StoppedBeforeDating_WritesTheSameDatesNextTime()
  {
    _dates.Failure = new InvalidOperationException("stopped");
    await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(new SeedOptions { Count = Count }));
    Dictionary<Guid, DateTimeOffset> pending = Assert.IsAssignableFrom<IReadOnlyList<PendingUploadDate>>(_store.Current?.PendingDates).ToDictionary(p => p.JobId, p => p.UploadedAt);
    _time.Advance(TimeSpan.FromDays(2));

    int exit = await RunAsync(new SeedOptions { Count = Count });

    Assert.Equal(0, exit);
    Assert.Equal(Count, _api.Uploads.Count);
    Assert.Equal(Count, pending.Count);
    Assert.Equal(pending, Assert.Single(_dates.Batches).ToDictionary(c => c.JobId, c => c.UploadedAt));
    Assert.Equal(["dates", "rebuild", "rebuilt"], _api.Log);
    Assert.False(_store.Current?.DatesUnfinished);
  }

  [Fact]
  public async Task RunAsync_StoppedBeforeTheRebuild_RebuildsNextTimeWithoutUploading()
  {
    _api.RebuildEnds = "failed";
    Assert.Equal(1, await RunAsync(new SeedOptions { Count = Count }));
    Assert.Contains("ended as failed: disk full", Output, StringComparison.Ordinal);
    Assert.True(_store.Current?.RebuildDue);
    _api.RebuildEnds = "done";

    int exit = await RunAsync(new SeedOptions { Count = Count });

    Assert.Equal(0, exit);
    Assert.Equal(Count, _api.Uploads.Count);
    Assert.Single(_dates.Batches);
    Assert.False(_store.Current?.RebuildDue);
  }

  [Fact]
  public async Task RunAsync_PendingJobOfAnEarlierRunFailed_IsReportedAndExitsOne()
  {
    SampleDocument document = SampleCorpus.Document(1, 9);
    Guid first = Guid.NewGuid();
    _api.AddBundle(first);
    _api.PreexistingMarkers = 3;
    _api.Fails = _ => true;
    Guid job = _api.AddJob(document.FileName);
    _store.Current = new SeedProgress(1, 0, 9, 3, first, 9, first, SpreadDays: 190, PendingDates: [new PendingUploadDate(9, job, _time.GetUtcNow())]);

    int exit = await RunAsync(new SeedOptions { Count = 9 });

    Assert.Equal(1, exit);
    Assert.Contains("FAILED document 9", Output, StringComparison.Ordinal);
    Assert.Empty(_dates.Batches);
    Assert.False(_store.Current?.DatesUnfinished);
  }

  [Fact]
  public async Task RunAsync_AnotherRebuildRunning_WaitsForItAndAsksAgain()
  {
    _api.OtherRebuildPolls = 3;

    Assert.Equal(0, await RunAsync(new SeedOptions { Count = Count }));

    Assert.Equal(["dates", "refused", "rebuild", "rebuilt"], _api.Log);
  }

  [Fact]
  public async Task RunAsync_RebuildWithoutProgress_StopsAtTheStallTimeout()
  {
    _api.RebuildHangs = true;

    int exit = await RunAsync(new SeedOptions { Count = Count, StallTimeout = TimeSpan.FromSeconds(60) });

    Assert.Equal(1, exit);
    Assert.Contains("made no progress for 00:01:00", Output, StringComparison.Ordinal);
    Assert.True(_store.Current?.RebuildDue);
  }

  [Fact]
  public async Task RunAsync_OtherSpreadThanBefore_IsRefusedWithoutUploading()
  {
    Guid first = Guid.NewGuid();
    _api.AddBundle(first);
    _store.Current = new SeedProgress(1, 0, 4, 2, first, 4, first, SpreadDays: 30);

    int exit = await RunAsync(new SeedOptions { Count = Count });

    Assert.Equal(1, exit);
    Assert.Empty(_api.Uploads);
    Assert.Contains("made with -SpreadDays 30, not 190", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_StaleProgressWithAnotherSpread_StartsAgain()
  {
    _store.Current = new SeedProgress(1, 0, 6, 2, Guid.NewGuid(), 4, Guid.NewGuid());

    Assert.Equal(0, await RunAsync(new SeedOptions { Count = Count }));

    Assert.Equal(Count, _api.Uploads.Count);
  }

  public void Dispose()
  {
    _api.Dispose();
    _output.Dispose();
  }

  private string Output => _output.ToString();

  private FakeScriniumApi.Upload UploadOf(SampleDocument document) => Assert.Single(_api.Uploads, u => u.FileName == document.FileName);

  // Documents 101 and up of a fast set are one-page PDFs, the quickest to make.
  private void ResumeFastSetAfter(int number, int spreadDays = 0)
  {
    Guid first = Guid.NewGuid();
    _api.AddBundle(first);
    _api.PreexistingMarkers = 1;
    _store.Current = new SeedProgress(1, 0, number, 1, first, number, first, Started: number, Fast: true, SpreadDays: spreadDays);
  }

  private static async Task WaitUntilAsync(Func<bool> condition)
  {
    for (int step = 0; !condition(); step++)
    {
      Assert.True(step < 1_000, "The condition was not met in time.");
      await Task.Delay(10, TestContext.Current.CancellationToken);
    }
  }

  // Runs the seeder while moving the fake clock along, so its polling and waits pass without real time.
  private async Task<int> RunAsync(SeedOptions options)
  {
    using (HttpClient client = new(_api, disposeHandler: false) { BaseAddress = Api })
    {
      SampleSeeder seeder = new(client, new FixedTokenSource(), _store, _dates, _time, _output);
      Task<int> run = seeder.RunAsync(options, TestContext.Current.CancellationToken);
      for (int step = 0; !run.IsCompleted; step++)
      {
        Assert.True(step < 100_000, "The run did not finish.");
        _time.Advance(TimeSpan.FromMilliseconds(500));
        await Task.Delay(1, TestContext.Current.CancellationToken);
      }

      return await run;
    }
  }
}