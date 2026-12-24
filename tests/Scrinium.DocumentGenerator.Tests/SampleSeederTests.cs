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

  [Fact]
  public async Task RunAsync_Upload_SendsTheFileAsMultipartWithItsContentType()
  {
    int exit = await RunAsync(new SeedOptions { Count = Count });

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
    await RunAsync(new SeedOptions { Count = Count });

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
    await RunAsync(new SeedOptions { Count = Count });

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

    int exit = await RunAsync(new SeedOptions { Count = Count, MaxInFlight = 2 });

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
      SampleSeeder seeder = new(client, new FixedTokenSource(), _store, _time, _output);
      Task<int> run = seeder.RunAsync(new SeedOptions { Count = 100 + jobs, Fast = true }, ct);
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

    Task<int> run = RunAsync(new SeedOptions { Count = before + uploads + 1, Fast = true, Uploads = uploads });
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

    await RunAsync(new SeedOptions { Count = Count });

    Assert.All(_api.Uploads, upload => Assert.Equal(3, _api.StatusRequests.Count(id => id == upload.JobId)));
  }

  [Fact]
  public async Task RunAsync_FailedJob_IsCountedAndPrintedAndTheRunGoesOnToExitOne()
  {
    string failing = SampleCorpus.Document(1, 5).FileName;
    _api.Fails = name => name == failing;

    int exit = await RunAsync(new SeedOptions { Count = Count });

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

    int exit = await RunAsync(new SeedOptions { Count = Count });

    Assert.Equal(1, exit);
    Assert.Contains("FAILED upload of document 9", Output, StringComparison.Ordinal);
    Assert.DoesNotContain(_api.Uploads, u => u.FileName == refused);
    Assert.True(_store.Current?.LastNumber < 9);
  }

  [Fact]
  public async Task RunAsync_AcceptedUploads_RecordProgressInOrder()
  {
    await RunAsync(new SeedOptions { Count = Count });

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

    int exit = await RunAsync(new SeedOptions { Count = Count });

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

    int exit = await RunAsync(new SeedOptions { Count = Count });

    Assert.Equal(0, exit);
    Assert.Empty(_api.Uploads);
    Assert.Contains("already loaded", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_FastRun_RecordsFastInTheProgress()
  {
    int exit = await RunAsync(new SeedOptions { Count = Count, Fast = true });

    Assert.Equal(0, exit);
    Assert.All(_store.Saves, s => Assert.True(s.Fast));
  }

  [Fact]
  public async Task RunAsync_FastRunAfterAMixedRun_IsRefusedWithoutUploading()
  {
    Guid first = Guid.NewGuid();
    _api.AddBundle(first);
    _store.Current = new SeedProgress(1, 0, 4, 2, first, 4, Guid.NewGuid());

    int exit = await RunAsync(new SeedOptions { Count = Count, Fast = true });

    Assert.Equal(1, exit);
    Assert.Empty(_api.Uploads);
    Assert.Contains("made with scan share 0, not -Fast", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_StaleProgress_StartsAgainFromDocumentOne()
  {
    _store.Current = new SeedProgress(1, 0, 6, 2, Guid.NewGuid(), 4, Guid.NewGuid());

    int exit = await RunAsync(new SeedOptions { Count = Count });

    Assert.Equal(0, exit);
    Assert.Equal(Count, _api.Uploads.Count);
    Assert.Contains("stale", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_SampleDocumentsWithoutProgress_ExitsOneWithoutUploading()
  {
    _api.PreexistingMarkers = 3;

    int exit = await RunAsync(new SeedOptions { Count = Count });

    Assert.Equal(1, exit);
    Assert.Empty(_api.Uploads);
    Assert.Contains("pass -Force", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_SampleDocumentsWithoutProgressAndForce_LoadsTheSetBesideThem()
  {
    _api.PreexistingMarkers = 3;

    int exit = await RunAsync(new SeedOptions { Count = Count, Force = true });

    Assert.Equal(0, exit);
    Assert.Equal(Count, _api.Uploads.Count);
  }

  [Fact]
  public async Task RunAsync_JobsThatNeverFinish_StopAtTheStallTimeout()
  {
    _api.PollsBeforeReady = int.MaxValue;

    int exit = await RunAsync(new SeedOptions { Count = Count, StallTimeout = TimeSpan.FromSeconds(30) });

    Assert.Equal(1, exit);
    Assert.Contains("no job finished for 0:00:30", Output, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_IndexCountMismatch_ExitsOne()
  {
    _api.IndexOffset = -1;

    int exit = await RunAsync(new SeedOptions { Count = Count });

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

    int exit = await RunAsync(new SeedOptions { Count = Count });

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

    int exit = await RunAsync(new SeedOptions { Count = Count });

    Assert.Equal(0, exit);
  }

  [Fact]
  public async Task RunAsync_ForcedRun_RecordsTheBaselineAndTheStartedUploads()
  {
    _api.PreexistingMarkers = 3;

    await RunAsync(new SeedOptions { Count = Count, Force = true });

    Assert.All(_store.Saves, save => Assert.Equal(3, save.Baseline));
    Assert.All(_store.Saves, save => Assert.InRange(save.Started, save.LastNumber, Count));
    Assert.Contains(_store.Saves, save => save.Started > save.LastNumber);
  }

  [Fact]
  public async Task RunAsync_Success_PrintsTheSummary()
  {
    int bundles = SampleCorpus.Enumerate(1, Count).Count(d => d.CreatesBundle);

    await RunAsync(new SeedOptions { Count = Count });

    Assert.Contains("Uploaded 10, Ready 10, Failed 0, Bundles " + bundles + ", indexed " + bundles + ",", Output, StringComparison.Ordinal);
  }

  public void Dispose()
  {
    _api.Dispose();
    _output.Dispose();
  }

  private string Output => _output.ToString();

  private FakeScriniumApi.Upload UploadOf(SampleDocument document) => Assert.Single(_api.Uploads, u => u.FileName == document.FileName);

  // Documents 101 and up of a fast set are one-page PDFs, the quickest to make.
  private void ResumeFastSetAfter(int number)
  {
    Guid first = Guid.NewGuid();
    _api.AddBundle(first);
    _api.PreexistingMarkers = 1;
    _store.Current = new SeedProgress(1, 0, number, 1, first, number, first, Started: number, Fast: true);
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
      SampleSeeder seeder = new(client, new FixedTokenSource(), _store, _time, _output);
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