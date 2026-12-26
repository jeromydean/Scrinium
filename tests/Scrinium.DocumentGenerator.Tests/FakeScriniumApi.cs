using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Scrinium.DocumentGenerator.Tests;

/// <summary>
/// An in-memory stand-in for the API endpoints the seeder calls: upload, upload status, search and bundle sheets.
/// It records every upload and status request, and jobs become ready after <see cref="PollsBeforeReady"/> polls.
/// </summary>
public sealed class FakeScriniumApi : HttpMessageHandler
{
  private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

  private readonly object _lock = new();
  private readonly Dictionary<Guid, Job> _jobs = [];
  private readonly HashSet<Guid> _bundles = [];
  private readonly List<Upload> _uploads = [];
  private readonly List<Guid> _statusRequests = [];
  private readonly List<string> _created = [];
  private readonly List<ListEntry> _types = [];
  private readonly List<ListEntry> _tags = [];
  private readonly List<ListEntry> _statuses = [];
  private readonly Dictionary<Guid, JsonElement> _work = [];
  private readonly List<Principal> _groups = [];
  private readonly List<string> _log = [];
  private Rebuild? _rebuild;
  private int _maxInFlight;
  private int _uploading;

  /// <summary>How many status polls answer Processing before a job is Ready.</summary>
  public int PollsBeforeReady { get; set; } = 1;

  /// <summary>Jobs whose file name this matches end Failed instead of Ready.</summary>
  public Func<string, bool> Fails { get; set; } = _ => false;

  /// <summary>Uploads whose file name this matches are refused with 400.</summary>
  public Func<string, bool> Refuses { get; set; } = _ => false;

  /// <summary>Uploads are answered only once this completes.</summary>
  public Task UploadGate { get; set; } = Task.CompletedTask;

  /// <summary>How many uploads are waiting for their answer.</summary>
  public int Uploading => Volatile.Read(ref _uploading);

  /// <summary>Sample bundles indexed before the run.</summary>
  public long PreexistingMarkers { get; set; }

  /// <summary>Added to the index count, to make it disagree.</summary>
  public long IndexOffset { get; set; }

  /// <summary>A rebuild somebody else started, active for this many polls.</summary>
  public int OtherRebuildPolls { get; set; }

  /// <summary>How a rebuild the run asks for ends.</summary>
  public string RebuildEnds { get; set; } = "done";

  /// <summary>Whether a rebuild never gets anywhere.</summary>
  public bool RebuildHangs { get; set; }

  /// <summary>The names of every type, tag and group the run created, in order.</summary>
  public IReadOnlyList<string> Created => _created;

  /// <summary>The bodies of the Access tags created, as JSON.</summary>
  public List<string> AccessTagBodies { get; } = [];

  /// <summary>What happened, in order: <c>dates</c> (see <see cref="Note"/>), <c>rebuild</c>, <c>refused</c> and <c>rebuilt</c>.</summary>
  public IReadOnlyList<string> Log => _log;

  /// <summary>Adds a line to <see cref="Log"/>.</summary>
  public void Note(string line) => _log.Add(line);

  /// <summary>Makes a document type exist and returns its id.</summary>
  public Guid AddType(string name, bool archived = false) => Add(_types, name, archived, null);

  /// <summary>Makes a tag of a kind (<c>tag</c> or <c>access</c>) exist and returns its id.</summary>
  public Guid AddTag(string name, string kind, bool archived = false) => Add(_tags, name, archived, kind);

  /// <summary>The name of the status with <paramref name="id"/>.</summary>
  public string StatusName(Guid id) => _statuses.Single(s => s.Id == id).Name;

  /// <summary>The principal of a dev user's token, as <c>/api/me</c> answers.</summary>
  public static Guid PrincipalOf(string token) => token == FixedTokenSource.AdminToken ? new Guid("0b1c4d2e-0000-4000-8000-00000000ad01") : new Guid("0b1c4d2e-0000-4000-8000-00000000ab01");

  /// <summary>The group's name, or <c>null</c> when <paramref name="id"/> isn't a group.</summary>
  public string? GroupName(Guid id) => _groups.SingleOrDefault(g => g.Id == id)?.DisplayName;

  /// <summary>The status, assignee and dates set on a bundle, as the body sent; <c>null</c> when none were.</summary>
  public JsonElement? WorkOf(Guid bundleId) => _work.TryGetValue(bundleId, out JsonElement body) ? body : null;

  /// <summary>Why setting a bundle's values is refused, or <c>null</c>.</summary>
  public string? WorkRefusal { get; set; }

  /// <summary>How many times setting values answers 503 before it works.</summary>
  public int WorkOutages { get; set; }

  /// <summary>Makes a group known and returns its id.</summary>
  public Guid AddGroup(string name)
  {
    Principal group = new(Guid.NewGuid(), "group", name);
    _groups.Add(group);
    return group.Id;
  }

  /// <summary>The name of the document type with <paramref name="id"/>.</summary>
  public string? TypeName(Guid? id) => _types.SingleOrDefault(t => t.Id == id)?.Name;

  /// <summary>The name of the tag with <paramref name="id"/>.</summary>
  public string TagName(Guid id) => _tags.Single(t => t.Id == id).Name;

  /// <summary>Every accepted upload, in the order it arrived.</summary>
  public IReadOnlyList<Upload> Uploads
  {
    get
    {
      lock (_lock)
      {
        return [.. _uploads];
      }
    }
  }

  /// <summary>The job ids of every status request, in order.</summary>
  public IReadOnlyList<Guid> StatusRequests
  {
    get
    {
      lock (_lock)
      {
        return [.. _statusRequests];
      }
    }
  }

  /// <summary>The most jobs that were accepted and not yet reported finished at the same time.</summary>
  public int MaxInFlight => _maxInFlight;

  /// <summary>Makes a job exist, as one an earlier run started, and returns its id.</summary>
  public Guid AddJob(string fileName)
  {
    Guid jobId = Guid.NewGuid();
    _jobs[jobId] = new Job(fileName);
    return jobId;
  }

  /// <summary>Makes a bundle exist, as one from an earlier run.</summary>
  public void AddBundle(Guid bundleId)
  {
    lock (_lock)
    {
      _bundles.Add(bundleId);
    }
  }

  /// <inheritdoc />
  protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
  {
    string path = request.RequestUri?.IsAbsoluteUri == true ? request.RequestUri.AbsolutePath : "/" + request.RequestUri?.OriginalString;
    string token = request.Headers.Authorization?.Parameter ?? string.Empty;
    if (request.Method == HttpMethod.Post && path == "/api/documents/upload")
    {
      return await UploadAsync(request.Content as MultipartFormDataContent ?? throw new InvalidOperationException("An upload must be multipart."), token, cancellationToken);
    }

    if (path.StartsWith("/api/documents/uploads/", StringComparison.Ordinal))
    {
      return Status(Guid.Parse(path["/api/documents/uploads/".Length..]));
    }

    if (path == "/api/me")
    {
      return JsonResponse(HttpStatusCode.OK, new { principalId = PrincipalOf(token) });
    }

    if (request.Method == HttpMethod.Post && path == "/api/bundles/properties" && request.Content is { } work)
    {
      return SetWork(await work.ReadFromJsonAsync<JsonElement>(cancellationToken), token);
    }

    if (await AdminAsync(request, path, cancellationToken) is { } answer)
    {
      return answer;
    }

    if (path.StartsWith("/api/search", StringComparison.Ordinal))
    {
      lock (_lock)
      {
        return JsonResponse(HttpStatusCode.OK, new { total = PreexistingMarkers + _uploads.Count(u => u.CreatedBundle) + IndexOffset, offset = 0, limit = 1, hits = Array.Empty<object>() });
      }
    }

    if (path.StartsWith("/api/bundles/", StringComparison.Ordinal) && path.EndsWith("/sheets", StringComparison.Ordinal))
    {
      Guid bundle = Guid.Parse(path["/api/bundles/".Length..^"/sheets".Length]);
      lock (_lock)
      {
        return _bundles.Contains(bundle) ? JsonResponse(HttpStatusCode.OK, new { sheets = Array.Empty<object>() }) : new HttpResponseMessage(HttpStatusCode.NotFound);
      }
    }

    return new HttpResponseMessage(HttpStatusCode.NotFound);
  }

  // Only the uploader may, and only a status the bundle's type has, as the API does.
  private HttpResponseMessage SetWork(JsonElement body, string token)
  {
    lock (_lock)
    {
      if (WorkOutages > 0)
      {
        WorkOutages--;
        return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
      }

      Guid bundle = body.GetProperty("bundleIds").EnumerateArray().Single().GetGuid();
      Upload upload = _uploads.Single(u => u.BundleId == bundle && u.CreatedBundle);
      bool badStatus = body.TryGetProperty("statusId", out JsonElement status) && _types.Single(t => t.Id == upload.TypeId).StatusIds?.Contains(status.GetGuid()) != true;
      string? reason = WorkRefusal ?? (upload.Token != token ? "You need Write on this document" : badStatus ? "This document's type doesn't use this status." : null);
      if (reason is null)
      {
        _work[bundle] = body;
      }

      return JsonResponse(HttpStatusCode.OK, new { results = new[] { new { bundleId = bundle, outcome = reason is null ? "changed" : "invalid", reason } }, mayNotOpen = 0 });
    }
  }

  private static Guid Add(List<ListEntry> list, string name, bool archived, string? kind)
  {
    ListEntry entry = new(Guid.NewGuid(), name, archived, kind);
    list.Add(entry);
    return entry.Id;
  }

  // The lists, groups and rebuilds; null for any other path.
  private async Task<HttpResponseMessage?> AdminAsync(HttpRequestMessage request, string path, CancellationToken cancellationToken)
  {
    string body = request.Method == HttpMethod.Post && request.Content is not null ? await request.Content.ReadAsStringAsync(cancellationToken) : "{}";
    using (JsonDocument json = JsonDocument.Parse(body))
    {
      string? name = json.RootElement.TryGetProperty("name", out JsonElement value) ? value.GetString() : null;
      switch (request.Method.Method + " " + path)
      {
        case "GET /api/document-types":
          return JsonResponse(HttpStatusCode.OK, _types);
        case "GET /api/statuses":
          return JsonResponse(HttpStatusCode.OK, _statuses);
        case "POST /api/admin/statuses":
          _created.Add(name ?? string.Empty);
          _statuses.Add(new ListEntry(Guid.NewGuid(), name ?? string.Empty, false, null) { Category = json.RootElement.GetProperty("category").GetString() });
          return JsonResponse(HttpStatusCode.Created, _statuses[^1]);
        case "GET /api/tags":
          return JsonResponse(HttpStatusCode.OK, _tags);
        case "GET /api/principals":
          return JsonResponse(HttpStatusCode.OK, _groups);
        case "POST /api/principals/groups":
          string group = json.RootElement.GetProperty("displayName").GetString() ?? string.Empty;
          _created.Add(group);
          AddGroup(group);
          return JsonResponse(HttpStatusCode.OK, _groups[^1]);
        case "POST /api/admin/document-types":
          _created.Add(name ?? string.Empty);
          AddType(name ?? string.Empty);
          _types[^1] = _types[^1] with { StatusIds = [.. json.RootElement.GetProperty("statusIds").EnumerateArray().Select(s => s.GetGuid())] };
          return JsonResponse(HttpStatusCode.Created, _types[^1]);
        case "POST /api/admin/tags":
          _created.Add(name ?? string.Empty);
          AddTag(name ?? string.Empty, "tag");
          return JsonResponse(HttpStatusCode.Created, _tags[^1]);
        case "POST /api/admin/access-tags":
          _created.Add(name ?? string.Empty);
          AccessTagBodies.Add(body);
          AddTag(name ?? string.Empty, "access");
          return JsonResponse(HttpStatusCode.Created, _tags[^1]);
        case "POST /api/admin/search-index/rebuilds" when OtherRebuildPolls > 0:
          _log.Add("refused");
          return new HttpResponseMessage(HttpStatusCode.Conflict);
        case "POST /api/admin/search-index/rebuilds":
          _log.Add("rebuild");
          _rebuild = new Rebuild(Guid.NewGuid(), "requested", 0, 10, null);
          return JsonResponse(HttpStatusCode.Accepted, _rebuild);
        case "GET /api/admin/search-index":
          return RebuildStatus();
        default:
          return null;
      }
    }
  }

  // A rebuild asked for is building at the first question and has ended at the second.
  private HttpResponseMessage RebuildStatus()
  {
    if (OtherRebuildPolls > 0)
    {
      OtherRebuildPolls--;
      return JsonResponse(HttpStatusCode.OK, new { activeRebuild = new Rebuild(Guid.Empty, "building", OtherRebuildPolls, 10, null), recentRebuilds = Array.Empty<Rebuild>() });
    }

    if (_rebuild is { State: "building" } && !RebuildHangs)
    {
      _rebuild = _rebuild with { State = RebuildEnds, LastError = RebuildEnds == "done" ? null : "disk full" };
      _log.Add("rebuilt");
    }
    else if (_rebuild is { State: "requested" })
    {
      _rebuild = _rebuild with { State = "building" };
    }

    bool active = _rebuild is { State: "building" };
    return JsonResponse(HttpStatusCode.OK, new { activeRebuild = active ? _rebuild : null, recentRebuilds = _rebuild is null ? [] : new[] { _rebuild } });
  }

  private async Task<HttpResponseMessage> UploadAsync(MultipartFormDataContent form, string token, CancellationToken cancellationToken)
  {
    HttpContent file = form.Single(part => part.Headers.ContentDisposition?.Name?.Trim('"') == "file");
    HttpContent? bundlePart = form.SingleOrDefault(part => part.Headers.ContentDisposition?.Name?.Trim('"') == "bundleId");
    string fileName = file.Headers.ContentDisposition?.FileNameStar ?? file.Headers.ContentDisposition?.FileName?.Trim('"') ?? string.Empty;
    byte[] bytes = await file.ReadAsByteArrayAsync(cancellationToken);
    Guid? bundleId = bundlePart is null ? null : Guid.Parse(await bundlePart.ReadAsStringAsync(cancellationToken));
    List<string> properties = [];
    foreach (HttpContent part in form.Where(part => part.Headers.ContentDisposition?.Name?.Trim('"') is "documentTypeId" or "tag"))
    {
      properties.Add(part.Headers.ContentDisposition?.Name?.Trim('"') + "=" + await part.ReadAsStringAsync(cancellationToken));
    }

    Interlocked.Increment(ref _uploading);
    await UploadGate.WaitAsync(cancellationToken);
    Interlocked.Decrement(ref _uploading);
    if (Refuses(fileName))
    {
      return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("The file type is not accepted.") };
    }

    lock (_lock)
    {
      Guid bundle = bundleId ?? Guid.NewGuid();
      _bundles.Add(bundle);
      Guid jobId = Guid.NewGuid();
      Upload upload = new(fileName, file.Headers.ContentType?.MediaType, bytes.Length, bundleId, bundle, token, jobId, bundleId is null)
      {
        TypeId = properties.Where(p => p.StartsWith("documentTypeId=", StringComparison.Ordinal)).Select(p => (Guid?)Guid.Parse(p["documentTypeId=".Length..])).SingleOrDefault(),
        TagIds = [.. properties.Where(p => p.StartsWith("tag=", StringComparison.Ordinal)).Select(p => Guid.Parse(p["tag=".Length..]))],
      };
      _uploads.Add(upload);
      _jobs[jobId] = new Job(fileName);
      _maxInFlight = Math.Max(_maxInFlight, _jobs.Values.Count(j => !j.Finished));
      return JsonResponse(HttpStatusCode.Accepted, new { jobId, bundleId = bundle, documentNumber = _uploads.Count });
    }
  }

  private HttpResponseMessage Status(Guid jobId)
  {
    lock (_lock)
    {
      _statusRequests.Add(jobId);
      Job job = _jobs[jobId];
      job.Polls++;
      string state = "Processing";
      if (job.Polls > PollsBeforeReady)
      {
        job.Finished = true;
        state = Fails(job.FileName) ? "Failed" : "Ready";
      }

      return JsonResponse(HttpStatusCode.OK, new { jobId, bundleId = Guid.Empty, documentNumber = 1, state, error = state == "Failed" ? "Text extraction failed" : null });
    }
  }

  private static HttpResponseMessage JsonResponse(HttpStatusCode status, object body) =>
    new(status) { Content = JsonContent.Create(body, options: Json) };

  /// <summary>An accepted upload.</summary>
  public sealed record Upload(string FileName, string? ContentType, long Length, Guid? AppendedTo, Guid BundleId, string Token, Guid JobId, bool CreatedBundle)
  {
    /// <summary>The document type sent with it.</summary>
    public Guid? TypeId { get; init; }

    /// <summary>The tags sent with it.</summary>
    public IReadOnlyList<Guid> TagIds { get; init; } = [];
  }

  private sealed record ListEntry(Guid Id, string Name, bool Archived, string? Kind)
  {
    public string? Category { get; init; }

    public IReadOnlyList<Guid>? StatusIds { get; init; }
  }

  private sealed record Principal(Guid Id, string Kind, string DisplayName);

  private sealed record Rebuild(Guid Id, string State, long Done, long Total, string? LastError);

  private sealed class Job(string fileName)
  {
    public string FileName { get; } = fileName;

    public int Polls { get; set; }

    public bool Finished { get; set; }
  }
}