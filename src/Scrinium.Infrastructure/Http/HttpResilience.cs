using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;

namespace Scrinium.Infrastructure.Http;

/// <summary>
/// The standard retries, timeouts and circuit breaker for the typed <see cref="HttpClient"/>s that
/// call Scrinium's internal services (OpenSearch, Gotenberg, Tika). Blob
/// storage isn't one of them: the AWS SDK has its own retries (<c>Storage:S3</c>).
/// </summary>
/// <remarks>
/// Every request is tried at most 1 + <see cref="MaxRetries"/> times, with exponential backoff and
/// jitter, after a transient failure (a network error, a timeout, 408, 429 or 5xx). A request marked
/// with <see cref="DisableRetry"/> is tried once, and a 429 it gets doesn't count for the circuit breaker: the service is
/// full, not broken, and its caller waits (Tika, ISSUE-18). Each attempt and the whole call have their own
/// timeout; <see cref="HttpClient.Timeout"/> is switched off so the handler decides. Any value can be
/// overridden in the client's configuration section, e.g. <c>Http:Resilience:Search:AttemptTimeout:Timeout</c>.
/// </remarks>
public static class HttpResilience
{
  /// <summary>Configuration section of the search clients (OpenSearch).</summary>
  public const string SearchSection = "Http:Resilience:Search";

  /// <summary>Configuration section of the document converter client (Gotenberg).</summary>
  public const string ConversionSection = "Http:Resilience:Conversion";

  /// <summary>Configuration section of the metadata and page-text extractor client (Tika).</summary>
  public const string ExtractionSection = "Http:Resilience:Extraction";

  /// <summary>Configuration section of the OCR client (Tika's OCR preset).</summary>
  public const string OcrSection = "Http:Resilience:Ocr";

  /// <summary>Retries after the first attempt.</summary>
  public const int MaxRetries = 3;

  /// <summary>Whole-call timeout of every other client.</summary>
  public static readonly TimeSpan DefaultTotalTimeout = TimeSpan.FromSeconds(30);

  /// <summary>Per-attempt timeout of every other client.</summary>
  public static readonly TimeSpan DefaultAttemptTimeout = TimeSpan.FromSeconds(10);

  /// <summary>
  /// Whole-call timeout of the document converter client. Gotenberg's own limit per request is 120 s
  /// (<c>--api-timeout</c> in <c>docker-compose.yml</c>), so its answer comes first. A conversion must
  /// finish well inside <c>ProcessingOptions.LeaseDuration</c> (10 minutes), with the blob upload.
  /// </summary>
  public static readonly TimeSpan ConversionTotalTimeout = TimeSpan.FromSeconds(150);

  /// <summary>Per-attempt timeout of the document converter client.</summary>
  public static readonly TimeSpan ConversionAttemptTimeout = TimeSpan.FromSeconds(150);

  /// <summary>
  /// Whole-call timeout of the extractor client. Tika stops a parse after 60 s and answers 503
  /// (<c>totalTaskTimeoutMillis</c> in <c>docker/tika/tika-config.json</c>), so its answer comes first. The extractor sends each request once
  /// (<see cref="DisableRetry"/>), so the two timeouts are the same. The spike measured 0.8 s for a 3.6 MB PDF
  /// (<c>docs/benchmarks/ING-5.md</c>); two calls fit well inside <c>ProcessingOptions.LeaseDuration</c> (10 minutes).
  /// </summary>
  public static readonly TimeSpan ExtractionTotalTimeout = TimeSpan.FromSeconds(90);

  /// <summary>Per-attempt timeout of the extractor client.</summary>
  public static readonly TimeSpan ExtractionAttemptTimeout = TimeSpan.FromSeconds(90);

  /// <summary>
  /// Whole-call timeout of the OCR client, for one page. Tika's 60 s task limit applies to its OCR preset too, so its
  /// 503 comes first. The client sends each request once (<see cref="DisableRetry"/>), so the two timeouts are the
  /// same. The spike measured at most 2 s per page (<c>docs/benchmarks/ING-3.md</c>).
  /// </summary>
  public static readonly TimeSpan OcrTotalTimeout = TimeSpan.FromSeconds(90);

  /// <summary>Per-attempt timeout of the OCR client.</summary>
  public static readonly TimeSpan OcrAttemptTimeout = TimeSpan.FromSeconds(90);

  private static readonly HttpRequestOptionsKey<bool> NoRetryKey = new("Scrinium.Http.NoRetry");

  /// <summary>
  /// Adds the standard resilience handler to a typed or named client. The conversion section (<see cref="ConversionSection"/>), the extraction
  /// section (<see cref="ExtractionSection"/>) and the OCR section (<see cref="OcrSection"/>) get longer timeouts; every other section the default ones.
  /// </summary>
  /// <param name="builder">The client's builder, from <c>AddHttpClient</c>.</param>
  /// <param name="configuration">The app's configuration.</param>
  /// <param name="section">The section that may override the defaults, e.g. <see cref="SearchSection"/>.</param>
  /// <returns>The resilience pipeline builder.</returns>
  public static IHttpStandardResiliencePipelineBuilder AddScriniumResilience(this IHttpClientBuilder builder, IConfiguration configuration, string section)
  {
    ArgumentNullException.ThrowIfNull(builder);
    ArgumentNullException.ThrowIfNull(configuration);
    ArgumentException.ThrowIfNullOrWhiteSpace(section);

    (TimeSpan total, TimeSpan attempt) = TimeoutsOf(section);

    builder.ConfigureHttpClient(client => client.Timeout = Timeout.InfiniteTimeSpan);
    IHttpStandardResiliencePipelineBuilder pipeline = builder.AddStandardResilienceHandler()
      .Configure(options => ApplyDefaults(options, total, attempt));

    // Binding refuses an empty section, and most deployments set nothing here.
    IConfigurationSection overrides = configuration.GetSection(section);
    if (overrides.Exists())
    {
      pipeline.Configure(overrides);
    }

    return pipeline.Configure(Finish);
  }

  /// <summary>Marks a request that must be tried only once, e.g. one whose body can't be sent again.</summary>
  /// <param name="request">The request.</param>
  public static void DisableRetry(HttpRequestMessage request)
  {
    ArgumentNullException.ThrowIfNull(request);
    request.Options.Set(NoRetryKey, true);
  }

  /// <summary>Whether <see cref="DisableRetry"/> was called for the request.</summary>
  /// <param name="request">The request.</param>
  public static bool IsRetryDisabled(HttpRequestMessage request)
  {
    ArgumentNullException.ThrowIfNull(request);
    return request.Options.TryGetValue(NoRetryKey, out bool noRetry) && noRetry;
  }

  // Each section's defaults, in one place.
  private static (TimeSpan Total, TimeSpan Attempt) TimeoutsOf(string section)
  {
    if (string.Equals(section, ConversionSection, StringComparison.OrdinalIgnoreCase))
    {
      return (ConversionTotalTimeout, ConversionAttemptTimeout);
    }

    if (string.Equals(section, ExtractionSection, StringComparison.OrdinalIgnoreCase))
    {
      return (ExtractionTotalTimeout, ExtractionAttemptTimeout);
    }

    if (string.Equals(section, OcrSection, StringComparison.OrdinalIgnoreCase))
    {
      return (OcrTotalTimeout, OcrAttemptTimeout);
    }

    return (DefaultTotalTimeout, DefaultAttemptTimeout);
  }

  private static void ApplyDefaults(HttpStandardResilienceOptions options, TimeSpan total, TimeSpan attempt)
  {
    options.TotalRequestTimeout.Timeout = total;
    options.AttemptTimeout.Timeout = attempt;
    options.Retry.MaxRetryAttempts = MaxRetries;
    options.Retry.BackoffType = DelayBackoffType.Exponential;
    options.Retry.UseJitter = true;
  }

  // Runs after the configuration section, so it sees the final timeouts.
  private static void Finish(HttpStandardResilienceOptions options)
  {
    // The circuit breaker requires a sampling window of at least twice the attempt timeout.
    TimeSpan minimumSampling = options.AttemptTimeout.Timeout * 2;
    if (options.CircuitBreaker.SamplingDuration < minimumSampling)
    {
      options.CircuitBreaker.SamplingDuration = minimumSampling;
    }

    Func<RetryPredicateArguments<HttpResponseMessage>, ValueTask<bool>> standard = options.Retry.ShouldHandle;
    options.Retry.ShouldHandle = args =>
      args.Context.GetRequestMessage() is { } request && IsRetryDisabled(request)
        ? ValueTask.FromResult(false)
        : standard(args);

    // A full service must not open the circuit, which would stop the requests it still answers.
    Func<CircuitBreakerPredicateArguments<HttpResponseMessage>, ValueTask<bool>> standardFailure = options.CircuitBreaker.ShouldHandle;
    options.CircuitBreaker.ShouldHandle = args =>
      args.Outcome.Result?.StatusCode == HttpStatusCode.TooManyRequests && args.Context.GetRequestMessage() is { } request && IsRetryDisabled(request)
        ? ValueTask.FromResult(false)
        : standardFailure(args);
  }
}