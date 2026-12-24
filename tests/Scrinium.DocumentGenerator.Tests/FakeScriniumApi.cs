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

  private async Task<HttpResponseMessage> UploadAsync(MultipartFormDataContent form, string token, CancellationToken cancellationToken)
  {
    HttpContent file = form.Single(part => part.Headers.ContentDisposition?.Name?.Trim('"') == "file");
    HttpContent? bundlePart = form.SingleOrDefault(part => part.Headers.ContentDisposition?.Name?.Trim('"') == "bundleId");
    string fileName = file.Headers.ContentDisposition?.FileNameStar ?? file.Headers.ContentDisposition?.FileName?.Trim('"') ?? string.Empty;
    byte[] bytes = await file.ReadAsByteArrayAsync(cancellationToken);
    Guid? bundleId = bundlePart is null ? null : Guid.Parse(await bundlePart.ReadAsStringAsync(cancellationToken));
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
      Upload upload = new(fileName, file.Headers.ContentType?.MediaType, bytes.Length, bundleId, bundle, token, jobId, bundleId is null);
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
  public sealed record Upload(string FileName, string? ContentType, long Length, Guid? AppendedTo, Guid BundleId, string Token, Guid JobId, bool CreatedBundle);

  private sealed class Job(string fileName)
  {
    public string FileName { get; } = fileName;

    public int Polls { get; set; }

    public bool Finished { get; set; }
  }
}