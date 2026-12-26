using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// Uploads the sample set (<see cref="SampleCorpus"/>) through the API, as a user would (TEST-5). Documents go in
/// number order, a few at a time; a group's later documents append to the bundle its first one made. Uploading pauses
/// while too many jobs are still processing, progress is recorded after each accepted upload so a later run resumes,
/// and at the end the run checks that the search index holds every bundle. New bundles get types and tags
/// (<see cref="SampleLabels"/>), then a status, an assignee and dates (<see cref="SampleWork"/>). The upload dates of
/// finished uploads are then spread over the last months in the dev database (<see cref="SampleUploadDate"/>), and the
/// search index is rebuilt once to learn them (UI-23a).
/// </summary>
public sealed class SampleSeeder
{
  /// <summary>
  /// How many jobs still processing are asked about at once, oldest first. A poll goes on with the next batch while
  /// batches hold finished jobs, so polling keeps up with any processing rate.
  /// </summary>
  public const int PollBatch = 20;

  /// <summary>How many failure reasons the summary lists.</summary>
  public const int MaxListedFailures = 20;

  /// <summary>How many tries an upload gets when the API is unreachable or answers with a server error.</summary>
  public const int UploadAttempts = 3;

  /// <summary>How many finished uploads get their spread dates in one transaction.</summary>
  public const int DateBatch = 500;

  /// <summary>Above this many bundles the index's count is an estimate (OpenSearch cardinality precision).</summary>
  public const long ExactCountLimit = 40_000;

  /// <summary>How far an estimated index count may be off.</summary>
  public const double EstimateTolerance = 0.02;

  /// <summary>How often jobs still processing are polled.</summary>
  public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

  /// <summary>How often a progress line is printed, besides every 100 documents.</summary>
  public static readonly TimeSpan ReportInterval = TimeSpan.FromSeconds(30);

  /// <summary>How long the run waits for the index to catch up with the last ready jobs.</summary>
  public static readonly TimeSpan IndexWait = TimeSpan.FromMinutes(2);

  /// <summary>How often the index count is asked for while waiting.</summary>
  public static readonly TimeSpan IndexPollInterval = TimeSpan.FromSeconds(2);

  private const string UploadPath = "api/documents/upload";
  private const string UploadStatusPath = "api/documents/uploads/";
  private const string BundlesPath = "api/bundles/";
  private const string PropertiesPath = "api/bundles/properties";
  private const int ReportEvery = 100;

  private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

  private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

  // PDFium is not used from several threads at once; scans are rare, so they are made one at a time.
  private static readonly SemaphoreSlim ScanLock = new(1, 1);

  private readonly HttpClient _api;
  private readonly ISeedTokenSource _tokens;
  private readonly ISeedProgressStore _progress;
  private readonly IUploadDateStore? _dates;
  private readonly SeedAdminApi _admin;
  private readonly TimeProvider _time;
  private readonly TextWriter _output;

  /// <summary>Creates the seeder.</summary>
  /// <param name="api">The client for the API, with its base address set.</param>
  /// <param name="tokens">The dev users' tokens.</param>
  /// <param name="progress">Where progress is kept between runs.</param>
  /// <param name="dates">Writes the spread upload dates; <c>null</c> only when runs keep the real dates.</param>
  /// <param name="time">The clock for rates, reports, polling and the stall timeout.</param>
  /// <param name="output">Where progress lines and the summary go.</param>
  public SampleSeeder(HttpClient api, ISeedTokenSource tokens, ISeedProgressStore progress, IUploadDateStore? dates, TimeProvider time, TextWriter output)
  {
    ArgumentNullException.ThrowIfNull(api);
    ArgumentNullException.ThrowIfNull(tokens);
    ArgumentNullException.ThrowIfNull(progress);
    ArgumentNullException.ThrowIfNull(time);
    ArgumentNullException.ThrowIfNull(output);
    _api = api;
    _tokens = tokens;
    _progress = progress;
    _dates = dates;
    _admin = new SeedAdminApi(api, tokens);
    _time = time;
    _output = output;
  }

  /// <summary>Loads documents 1 to <see cref="SeedOptions.Count"/>, continuing after earlier progress.</summary>
  /// <returns>
  /// 0 when everything was loaded and indexed; 1 when an upload or a job failed, the index count didn't match, the run
  /// stalled, the index could not be rebuilt, or the stack holds sample documents from a run without progress.
  /// </returns>
  public async Task<int> RunAsync(SeedOptions options, CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(options);
    if (options.SpreadDays > 0 && _dates is null)
    {
      throw new InvalidOperationException("Spreading the upload dates needs the dev database.");
    }

    SeedProgress? progress = options.Force ? null : await _progress.LoadAsync(options.Seed, cancellationToken);

    // Before comparing options: progress of a stack that was reset binds nobody.
    if (progress is not null && !await BundleExistsAsync(progress.FirstBundleId, cancellationToken))
    {
      await _output.WriteLineAsync("The progress file is stale (its first bundle no longer exists); starting again from document 1.");
      progress = null;
    }

    if (progress is not null && (progress.ScanShare != options.ScanShare || progress.Fast != options.Fast))
    {
      await _output.WriteLineAsync("The progress for seed " + Text(options.Seed) + " was made with " + Mix(progress.ScanShare, progress.Fast) + ", not " + Mix(options.ScanShare, options.Fast) + ". Pass -Force to load the set again.");
      return 1;
    }

    if (progress is not null && progress.SpreadDays != options.SpreadDays)
    {
      await _output.WriteLineAsync("The progress for seed " + Text(options.Seed) + " was made with -SpreadDays " + Text(progress.SpreadDays) + ", not " + Text(options.SpreadDays) + ". Pass -Force to load the set again.");
      return 1;
    }

    if (progress is not null && progress.LastNumber >= options.Count)
    {
      await _output.WriteLineAsync("Sample set already loaded: documents 1 to " + Text(progress.LastNumber) + " of seed " + Text(options.Seed) + ".");
      if (!progress.DatesUnfinished)
      {
        return 0;
      }

      await _output.WriteLineAsync("Finishing its upload dates.");
    }

    if (progress is null && !options.Force && await MarkerCountAsync(cancellationToken) > 0)
    {
      await _output.WriteLineAsync("Sample documents exist from a run without progress; pass -Force to load the set again.");
      return 1;
    }

    if (progress is not null && progress.LastNumber < options.Count)
    {
      await _output.WriteLineAsync("Resuming after document " + Text(progress.LastNumber) + ".");
    }

    // A forced run adds bundles beside any sample bundles already indexed; the index check expects both, also when
    // the forced run is resumed later.
    long baseline = progress?.Baseline ?? (options.Force ? await MarkerCountAsync(cancellationToken) : 0);
    SampleListIds? lists = progress?.LastNumber >= options.Count ? null : await new SampleListSetup(_admin, _output).EnsureAsync(cancellationToken);
    Run run = new(this, options, progress, baseline, lists);
    return await run.ExecuteAsync(cancellationToken);
  }

  private async Task<bool> BundleExistsAsync(Guid bundleId, CancellationToken cancellationToken)
  {
    using (HttpRequestMessage request = await RequestAsync(HttpMethod.Get, BundlesPath + Uri.EscapeDataString(Text(bundleId)) + "/sheets", SampleUploader.Admin, cancellationToken))
    using (HttpResponseMessage response = await _api.SendAsync(request, cancellationToken))
    {
      if (response.StatusCode == HttpStatusCode.NotFound)
      {
        return false;
      }

      response.EnsureSuccessStatusCode();
      return true;
    }
  }

  private async Task<long> MarkerCountAsync(CancellationToken cancellationToken)
  {
    string path = "api/search?q=" + Uri.EscapeDataString(SampleVocabulary.Marker) + "&limit=1";
    using (HttpRequestMessage request = await RequestAsync(HttpMethod.Get, path, SampleUploader.Admin, cancellationToken))
    using (HttpResponseMessage response = await _api.SendAsync(request, cancellationToken))
    {
      response.EnsureSuccessStatusCode();
      SearchTotal total = await response.Content.ReadFromJsonAsync<SearchTotal>(Json, cancellationToken)
        ?? throw new InvalidOperationException("The search response was empty.");
      return total.Total;
    }
  }

  private async Task<UploadResult> UploadAsync(SampleDocument document, Guid? bundleId, Guid? typeId, IReadOnlyList<Guid> tagIds, IReadOnlyDictionary<string, object>? work, DateTimeOffset? uploadedAt, CancellationToken cancellationToken)
  {
    byte[] bytes = await BytesAsync(document, cancellationToken);
    string reason = "no answer";
    for (int attempt = 1; attempt <= UploadAttempts; attempt++)
    {
      try
      {
        using (MultipartFormDataContent form = new())
        {
          ByteArrayContent file = new(bytes);
          file.Headers.ContentType = new MediaTypeHeaderValue(document.ContentType);
          form.Add(file, "file", document.FileName);
          if (bundleId is { } bundle)
          {
            form.Add(new StringContent(Text(bundle)), "bundleId");
          }

          if (typeId is { } type)
          {
            form.Add(new StringContent(Text(type)), "documentTypeId");
          }

          foreach (Guid tagId in tagIds)
          {
            form.Add(new StringContent(Text(tagId)), "tag");
          }

          using (HttpRequestMessage request = await RequestAsync(HttpMethod.Post, UploadPath, document.Uploader, cancellationToken))
          {
            request.Content = form;
            using (HttpResponseMessage response = await _api.SendAsync(request, cancellationToken))
            {
              if (response.StatusCode == HttpStatusCode.Accepted)
              {
                UploadAccepted accepted = await response.Content.ReadFromJsonAsync<UploadAccepted>(Json, cancellationToken)
                  ?? throw new InvalidOperationException("The upload response was empty.");
                string? error = work is null ? null : await SetWorkAsync(document.Uploader, accepted.BundleId, work, cancellationToken);
                return new UploadResult(document, accepted.JobId, accepted.BundleId, uploadedAt, error);
              }

              string body = await response.Content.ReadAsStringAsync(cancellationToken);
              reason = Text((int)response.StatusCode) + " " + response.ReasonPhrase + ": " + body;
              if ((int)response.StatusCode < 500)
              {
                return new UploadResult(document, Guid.Empty, Guid.Empty, uploadedAt, reason);
              }
            }
          }
        }
      }
      catch (HttpRequestException exception)
      {
        reason = exception.Message;
      }

      if (attempt < UploadAttempts)
      {
        await Task.Delay(TimeSpan.FromSeconds(2 * attempt), _time, cancellationToken);
      }
    }

    return new UploadResult(document, Guid.Empty, Guid.Empty, uploadedAt, reason);
  }

  // Sets the new bundle's status, assignee and dates as its uploader; returns why it failed, or null.
  private async Task<string?> SetWorkAsync(SampleUploader uploader, Guid bundleId, IReadOnlyDictionary<string, object> work, CancellationToken cancellationToken)
  {
    Dictionary<string, object> body = new(work) { ["bundleIds"] = new[] { bundleId } };
    for (int attempt = 1; ; attempt++)
    {
      try
      {
        PropertiesAnswer answer = await _admin.SendAsync<PropertiesAnswer>(uploader, HttpMethod.Post, PropertiesPath, body, cancellationToken);
        return answer.Results.FirstOrDefault(r => r.Reason is not null)?.Reason;
      }
      catch (HttpRequestException exception) when (attempt < UploadAttempts && exception.StatusCode is null or >= HttpStatusCode.InternalServerError)
      {
        await Task.Delay(TimeSpan.FromSeconds(2 * attempt), _time, cancellationToken);
      }
      catch (HttpRequestException exception)
      {
        return exception.Message;
      }
    }
  }

  private static async Task<byte[]> BytesAsync(SampleDocument document, CancellationToken cancellationToken)
  {
    if (!document.Scanned)
    {
      return await Task.Run(() => SampleWriter.Bytes(document), cancellationToken);
    }

    await ScanLock.WaitAsync(cancellationToken);
    try
    {
      return await Task.Run(() => SampleWriter.Bytes(document), cancellationToken);
    }
    finally
    {
      ScanLock.Release();
    }
  }

  private async Task<JobStatus?> StatusAsync(InFlightJob job, CancellationToken cancellationToken)
  {
    try
    {
      using (HttpRequestMessage request = await RequestAsync(HttpMethod.Get, UploadStatusPath + Uri.EscapeDataString(Text(job.JobId)), job.Uploader, cancellationToken))
      using (HttpResponseMessage response = await _api.SendAsync(request, cancellationToken))
      {
        if (!response.IsSuccessStatusCode)
        {
          // Asked again at the next poll; the stall timeout ends a run whose jobs never finish.
          return null;
        }

        return await response.Content.ReadFromJsonAsync<JobStatus>(Json, cancellationToken);
      }
    }
    catch (HttpRequestException)
    {
      return null;
    }
  }

  private async Task<HttpRequestMessage> RequestAsync(HttpMethod method, string path, SampleUploader uploader, CancellationToken cancellationToken)
  {
    string token = await _tokens.GetTokenAsync(uploader, cancellationToken);
    HttpRequestMessage request = new(method, new Uri(path, UriKind.Relative));
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    return request;
  }

  private static string Text(int value) => value.ToString(Invariant);

  private static string Text(long value) => value.ToString(Invariant);

  private static string Text(double value) => value.ToString(Invariant);

  private static string Text(Guid value) => value.ToString("D", Invariant);

  // How a set's documents were made, for the message that refuses to mix two sets.
  private static string Mix(double scanShare, bool fast) => fast ? "-Fast" : "scan share " + Text(scanShare);

  private static string Duration(TimeSpan duration) =>
    ((int)duration.TotalHours).ToString(Invariant) + ":" + duration.Minutes.ToString("D2", Invariant) + ":" + duration.Seconds.ToString("D2", Invariant);

  /// <summary>Writes a remaining time with its units, e.g. <c>46 min</c> or <c>1 h 05 min</c>; <c>0:46</c> read as 46 seconds.</summary>
  /// <param name="duration">The time left.</param>
  public static string DescribeRemaining(TimeSpan duration)
  {
    if (duration < TimeSpan.FromMinutes(1))
    {
      return "under 1 min";
    }

    int hours = (int)duration.TotalHours;
    return hours == 0
      ? duration.Minutes.ToString(Invariant) + " min"
      : hours.ToString(Invariant) + " h " + duration.Minutes.ToString("D2", Invariant) + " min";
  }

  private sealed record UploadAccepted(Guid JobId, Guid BundleId, long DocumentNumber);

  private sealed record JobStatus(Guid JobId, string State, string? Error);

  private sealed record SearchTotal(long Total);

  private sealed record PropertiesAnswer(IReadOnlyList<PropertiesOutcome> Results);

  private sealed record PropertiesOutcome(string Outcome, string? Reason);

  private sealed record UploadResult(SampleDocument Document, Guid JobId, Guid BundleId, DateTimeOffset? UploadedAt, string? Error);

  // Earlier: accepted by a run that was stopped before its date was written; it isn't counted again.
  private sealed record InFlightJob(int Number, int Group, string FileName, int Pages, Guid JobId, SampleUploader Uploader, bool Earlier = false);

  // One run's state: the loop that schedules uploads, polls jobs, records progress and reports.
  private sealed class Run
  {
    private readonly SampleSeeder _seeder;
    private readonly SeedOptions _options;
    private readonly int _start;
    private readonly int _bundlesBefore;
    private readonly long _baseline;
    private readonly int _extra;
    private readonly SampleListIds? _lists;
    private readonly Dictionary<int, DateTimeOffset> _groupDates = [];
    private readonly Dictionary<Guid, PendingUploadDate> _pendingDates = [];
    private readonly List<PendingUploadDate> _datesToWrite = [];
    private bool _rebuildDue;
    private int _highestStarted;
    private readonly List<Task<UploadResult>> _uploads = [];
    private readonly List<InFlightJob> _inFlight = [];
    private readonly Dictionary<int, Guid> _groupBundles = [];
    private readonly Dictionary<int, UploadResult> _acceptedAhead = [];
    private readonly List<string> _failures = [];
    private readonly DateTimeOffset _started;
    private readonly DateOnly _today;
    private SeedProgress? _progress;
    private int _contiguous;
    private int _bundles;
    private int _accepted;
    private int _ready;
    private int _failed;
    private long _readySheets;
    private readonly BundleTally _bundleTally = new();
    private string? _fatal;
    private DateTimeOffset _lastActivity;
    private DateTimeOffset _lastReport;

    public Run(SampleSeeder seeder, SeedOptions options, SeedProgress? progress, long baseline, SampleListIds? lists)
    {
      _lists = lists;
      _baseline = baseline;
      _seeder = seeder;
      _options = options;
      _progress = progress;
      _start = (progress?.LastNumber ?? 0) + 1;
      _contiguous = _start - 1;
      _bundlesBefore = progress?.Bundles ?? 0;
      _bundles = _bundlesBefore;
      if (progress is not null)
      {
        _groupBundles[progress.LastGroup] = progress.LastGroupBundleId;

        // Uploads the interruption cut short may have been accepted; uploading them again can make their bundles twice.
        _extra = progress.ExtraBundles + Enumerable.Range(progress.LastNumber + 1, Math.Max(0, progress.Started - progress.LastNumber))
          .Count(number => SampleCorpus.Document(options.Seed, number, options.ScanShare, options.Fast).CreatesBundle);

        _rebuildDue = progress.RebuildDue;
        if (progress.LastGroupUploadedAt is { } groupDate)
        {
          _groupDates[progress.LastGroup] = groupDate;
        }

        foreach (PendingUploadDate pending in progress.PendingDates ?? [])
        {
          SampleDocument document = SampleCorpus.Document(options.Seed, pending.Number, options.ScanShare, options.Fast);
          _pendingDates[pending.JobId] = pending;
          _inFlight.Add(new InFlightJob(pending.Number, document.Group, document.FileName, document.PageCount, pending.JobId, document.Uploader, Earlier: true));
        }
      }

      _highestStarted = _contiguous;
      _started = seeder._time.GetUtcNow();
      _today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_started, seeder._time.LocalTimeZone).DateTime);
      _lastActivity = _started;
      _lastReport = _started;
    }

    private TimeProvider Time => _seeder._time;

    private TextWriter Output => _seeder._output;

    public async Task<int> ExecuteAsync(CancellationToken cancellationToken)
    {
      int next = _start;
      SampleDocument? waiting = null;
      Task pollTick = Task.Delay(PollInterval, Time, cancellationToken);
      while (true)
      {
        while (_fatal is null && _uploads.Count < _options.Uploads && next <= _options.Count && _inFlight.Count + _uploads.Count < _options.MaxInFlight)
        {
          waiting ??= SampleCorpus.Document(_options.Seed, next, _options.ScanShare, _options.Fast);
          Guid? bundle = null;
          if (!waiting.CreatesBundle)
          {
            if (!_groupBundles.TryGetValue(waiting.Group, out Guid groupBundle))
            {
              // The group's first upload hasn't been accepted yet.
              break;
            }

            bundle = groupBundle;
          }

          _highestStarted = Math.Max(_highestStarted, next);
          _bundleTally.FileStarted(waiting.Group);
          if (_progress is not null)
          {
            _progress = _progress with { Started = _highestStarted };
            await SaveProgressAsync(cancellationToken);
          }

          // Only the document that makes the bundle may label it.
          SampleLabelSet? labels = waiting.CreatesBundle ? SampleLabels.For(_options.Seed, waiting) : null;
          _uploads.Add(_seeder.UploadAsync(
            waiting,
            bundle,
            labels is null ? null : _lists?.TypeIdOf(labels),
            labels is null ? [] : _lists?.TagIdsOf(labels) ?? [],
            labels is null ? null : WorkOf(waiting, labels),
            DateOf(waiting),
            cancellationToken));
          waiting = null;
          next++;
        }

        if (_uploads.Count == 0 && _inFlight.Count == 0 && (next > _options.Count || _fatal is not null))
        {
          break;
        }

        Task finished = await Task.WhenAny([.. _uploads, pollTick]);
        if (finished == pollTick)
        {
          await pollTick;
          await PollAsync(cancellationToken);
          pollTick = Task.Delay(PollInterval, Time, cancellationToken);
          DateTimeOffset now = Time.GetUtcNow();
          if (now - _lastReport >= ReportInterval)
          {
            await ReportAsync();
          }

          if (now - _lastActivity > _options.StallTimeout)
          {
            await Output.WriteLineAsync("No upload was accepted and no job finished for " + Duration(_options.StallTimeout) + "; stopping. Run again to resume.");
            await SummaryAsync(null);
            return 1;
          }

          continue;
        }

        Task<UploadResult> upload = (Task<UploadResult>)finished;
        _uploads.Remove(upload);
        await AcceptAsync(await upload, cancellationToken);
      }

      if (_fatal is not null)
      {
        await Output.WriteLineAsync("Stopped: " + _fatal);
        await SummaryAsync(null);
        return 1;
      }

      await WriteDatesAsync(cancellationToken);

      // Also forgets the dates of failed uploads, which keep their real ones.
      await SaveProgressAsync(cancellationToken);
      if (_rebuildDue)
      {
        await Output.WriteLineAsync("Upload dates are spread over " + Text(_options.SpreadDays) + " days.");
        if (!await new SeedIndexRebuild(_seeder._admin, Time, Output).RunAsync(_options.StallTimeout, cancellationToken))
        {
          await SummaryAsync(null);
          return 1;
        }

        _rebuildDue = false;
        await SaveProgressAsync(cancellationToken);
      }

      long indexed = await WaitForIndexAsync(cancellationToken);
      long expected = _baseline + _bundles;
      bool indexOk = IndexMatches(indexed, expected, _extra);
      await SummaryAsync(indexed);
      if (!indexOk)
      {
        string range = _extra > 0 ? Text(expected) + " to " + Text(expected + _extra) : Text(expected);
        await Output.WriteLineAsync("The index counts " + Text(indexed) + " bundles with the marker, but expected " + range + ".");
      }
      else if (indexed > expected)
      {
        await Output.WriteLineAsync(Text(indexed - expected) + " bundle(s) were made twice by uploads that an interruption cut short.");
      }

      return _failed == 0 && indexOk ? 0 : 1;
    }

    private async Task AcceptAsync(UploadResult result, CancellationToken cancellationToken)
    {
      SampleDocument document = result.Document;
      if (result.Error is not null)
      {
        _fatal ??= "the upload of document " + Text(document.Number) + " (" + document.FileName + ") was refused: " + result.Error;
        await Output.WriteLineAsync("FAILED upload of document " + Text(document.Number) + " (" + document.FileName + "): " + result.Error);
        return;
      }

      _accepted++;
      _lastActivity = Time.GetUtcNow();
      _inFlight.Add(new InFlightJob(document.Number, document.Group, document.FileName, document.PageCount, result.JobId, document.Uploader));
      if (document.CreatesBundle)
      {
        _groupBundles[document.Group] = result.BundleId;
      }

      if (result.UploadedAt is { } uploadedAt)
      {
        _pendingDates[result.JobId] = new PendingUploadDate(document.Number, result.JobId, uploadedAt);
      }

      _acceptedAhead[document.Number] = result;
      int before = _contiguous;
      while (_acceptedAhead.Remove(_contiguous + 1, out UploadResult? accepted))
      {
        _contiguous++;
        _bundles += accepted.Document.CreatesBundle ? 1 : 0;
        Guid groupBundle = accepted.Document.CreatesBundle ? accepted.BundleId : _groupBundles.GetValueOrDefault(accepted.Document.Group, accepted.BundleId);
        _progress = new SeedProgress(
          _options.Seed,
          _options.ScanShare,
          _contiguous,
          _bundles,
          _contiguous == 1 ? accepted.BundleId : _progress?.FirstBundleId ?? accepted.BundleId,
          accepted.Document.Group,
          groupBundle,
          Math.Max(_highestStarted, _contiguous),
          _baseline,
          _extra,
          _options.Fast,
          _options.SpreadDays,
          _groupDates.TryGetValue(accepted.Document.Group, out DateTimeOffset groupDate) ? groupDate : null);
      }

      if (_contiguous != before && _progress is not null)
      {
        // Groups are consecutive, so nothing after the recorded document appends to an earlier group.
        foreach (int done in _groupBundles.Keys.Where(group => group < _progress.LastGroup).ToList())
        {
          _groupBundles.Remove(done);
          _groupDates.Remove(done);
        }
      }

      // Also when an earlier document is still on its way: this one's date must not be forgotten.
      await SaveProgressAsync(cancellationToken);

      if (_accepted % ReportEvery == 0)
      {
        await ReportAsync();
      }
    }

    // The status, assignee and dates as the API's fields; every document has at least its date.
    private Dictionary<string, object> WorkOf(SampleDocument document, SampleLabelSet labels)
    {
      SampleWorkSet work = SampleWork.For(_options.Seed, document, labels, _today);
      Dictionary<string, object> fields = new(StringComparer.Ordinal) { ["documentDate"] = work.DocumentDate };
      if (_lists?.StatusIdOf(labels, work) is { } statusId)
      {
        fields["statusId"] = statusId;
      }

      if (_lists?.AssigneeIdOf(work) is { } assigneeId)
      {
        fields["assignedToId"] = assigneeId;
      }

      if (work.DueDate is { } due)
      {
        fields["dueDate"] = due;
      }

      if (work.ExpiresDate is { } expires)
      {
        fields["expiresDate"] = expires;
      }

      return fields;
    }

    // The spread upload time, or null to keep the real one. A group's documents are asked for in order.
    private DateTimeOffset? DateOf(SampleDocument document)
    {
      if (_options.SpreadDays == 0)
      {
        return null;
      }

      if (!_groupDates.TryGetValue(document.Group, out DateTimeOffset first))
      {
        first = SampleUploadDate.First(_options.Seed, document.Group, _options.SpreadDays, _started, Time.LocalTimeZone);
        _groupDates[document.Group] = first;
      }

      return document.CreatesBundle
        ? first
        : SampleUploadDate.Later(_options.Seed, document.Group, document.GroupPosition, first, _started, Time.LocalTimeZone);
    }

    // Before document 1 is accepted there is nothing to resume from, so nothing to record.
    private async Task SaveProgressAsync(CancellationToken cancellationToken)
    {
      if (_progress is not null)
      {
        _progress = _progress with { PendingDates = _pendingDates.Count == 0 ? null : [.. _pendingDates.Values], RebuildDue = _rebuildDue };
        await _seeder._progress.SaveAsync(_progress, cancellationToken);
      }
    }

    private async Task WriteDatesAsync(CancellationToken cancellationToken)
    {
      foreach (PendingUploadDate[] batch in _datesToWrite.Chunk(DateBatch))
      {
        if (_seeder._dates is { } dates)
        {
          await dates.WriteAsync([.. batch.Select(d => new UploadDateChange(d.JobId, d.UploadedAt))], cancellationToken);
        }

        // Stopped before this is saved, the next run writes the same dates again, which changes nothing.
        _rebuildDue = true;
        foreach (PendingUploadDate written in batch)
        {
          _pendingDates.Remove(written.JobId);
        }

        await SaveProgressAsync(cancellationToken);
        _lastActivity = Time.GetUtcNow();
      }

      _datesToWrite.Clear();
    }

    private async Task PollAsync(CancellationToken cancellationToken)
    {
      // A copy: finished jobs leave _inFlight. Jobs finish roughly in order, so a batch without one ends the poll.
      foreach (InFlightJob[] batch in _inFlight.ToList().Chunk(PollBatch))
      {
        if (!await PollBatchAsync(batch, cancellationToken))
        {
          break;
        }
      }

      if (_datesToWrite.Count >= DateBatch)
      {
        await WriteDatesAsync(cancellationToken);
      }
    }

    // Asks about each job of the batch once; returns whether any had finished.
    private async Task<bool> PollBatchAsync(InFlightJob[] batch, CancellationToken cancellationToken)
    {
      bool anyFinished = false;
      JobStatus?[] statuses = await Task.WhenAll(batch.Select(job => _seeder.StatusAsync(job, cancellationToken)));
      for (int i = 0; i < batch.Length; i++)
      {
        InFlightJob job = batch[i];
        switch (statuses[i]?.State)
        {
          case "Ready":
            if (!job.Earlier)
            {
              _ready++;
              _readySheets += job.Pages;
              _bundleTally.FileReady(job.Group);
            }

            if (_pendingDates.TryGetValue(job.JobId, out PendingUploadDate? date))
            {
              _datesToWrite.Add(date);
            }

            break;
          case "Failed":
            _failed++;
            _pendingDates.Remove(job.JobId);
            string reason = "document " + Text(job.Number) + " (" + job.FileName + "): " + (statuses[i]?.Error ?? "no reason given");
            _failures.Add(reason);
            await Output.WriteLineAsync("FAILED " + reason);
            break;
          default:
            continue;
        }

        _inFlight.Remove(job);
        _lastActivity = Time.GetUtcNow();
        anyFinished = true;
      }

      return anyFinished;
    }

    private async Task<long> WaitForIndexAsync(CancellationToken cancellationToken)
    {
      DateTimeOffset deadline = Time.GetUtcNow() + IndexWait;
      long indexed = await _seeder.MarkerCountAsync(cancellationToken);
      while (!IndexMatches(indexed, _baseline + _bundles, _extra) && Time.GetUtcNow() < deadline)
      {
        await Task.Delay(IndexPollInterval, Time, cancellationToken);
        indexed = await _seeder.MarkerCountAsync(cancellationToken);
      }

      return indexed;
    }

    // Exact up to ExactCountLimit, an estimate above it; bundles made twice after an interruption are allowed, missing ones never.
    private static bool IndexMatches(long indexed, long bundles, int extra) =>
      bundles <= ExactCountLimit
        ? indexed >= bundles && indexed <= bundles + extra
        : indexed >= bundles * (1 - EstimateTolerance) && indexed <= (bundles + extra) * (1 + EstimateTolerance);

    private async Task ReportAsync()
    {
      DateTimeOffset now = Time.GetUtcNow();
      _lastReport = now;
      double minutes = Math.Max((now - _started).TotalMinutes, 1.0 / 60);
      double filesPerMinute = _ready / minutes;
      int remaining = _options.Count - (_start - 1) - _ready - _failed;
      string eta = filesPerMinute > 0 ? DescribeRemaining(TimeSpan.FromMinutes(remaining / filesPerMinute)) : "?";
      await Output.WriteLineAsync(
        "source files: uploaded " + Text(_start - 1 + _accepted) + "/" + Text(_options.Count)
        + ", ready " + Text(_ready) + ", failed " + Text(_failed) + ", in flight " + Text(_inFlight.Count)
        + ", " + Rates(minutes) + ", ETA " + eta);
    }

    // A bundle counts once all its files are ready, so the rate means finished bundles.
    private string Rates(double minutes) =>
      Text((long)(_ready / minutes)) + " source files/min ("
      + Text((long)(_bundleTally.Finished(allStarted: _highestStarted >= _options.Count) / minutes)) + " bundles/min, "
      + Text((long)(_readySheets / minutes)) + " sheets/min)";

    private async Task SummaryAsync(long? indexed)
    {
      TimeSpan elapsed = Time.GetUtcNow() - _started;
      double minutes = Math.Max(elapsed.TotalMinutes, 1.0 / 60);
      await Output.WriteLineAsync(
        "Uploaded " + Text(_accepted) + ", Ready " + Text(_ready) + ", Failed " + Text(_failed)
        + ", Bundles " + Text(_bundles) + ", indexed " + (indexed is { } count ? Text(count - _baseline) : "not checked")
        + ", " + Text(_readySheets) + " sheets in " + Duration(elapsed) + ", " + Rates(minutes));
      if (_bundlesBefore > 0)
      {
        await Output.WriteLineAsync("Documents 1 to " + Text(_start - 1) + " were loaded by earlier runs.");
      }

      foreach (string failure in _failures.Take(MaxListedFailures))
      {
        await Output.WriteLineAsync("  " + failure);
      }

      if (_failures.Count > MaxListedFailures)
      {
        await Output.WriteLineAsync("  ... and " + Text(_failures.Count - MaxListedFailures) + " more");
      }
    }
  }
}