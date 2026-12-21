using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.Retry;

namespace Scrinium.Infrastructure.Http;

/// <summary>
/// The standard retries, timeouts and circuit breaker for the typed <see cref="HttpClient"/>s that
/// call Scrinium's internal services (SeaweedFS, Solr; later Tika, Gotenberg, S3).
/// </summary>
/// <remarks>
/// Every request is tried at most 1 + <see cref="MaxRetries"/> times, with exponential backoff and
/// jitter, after a transient failure (a network error, a timeout, 408, 429 or 5xx). A request marked
/// with <see cref="DisableRetry"/> is tried once. Each attempt and the whole call have their own
/// timeout; <see cref="HttpClient.Timeout"/> is switched off so the handler decides. Any value can be
/// overridden in the client's configuration section, e.g. <c>Http:Resilience:Search:AttemptTimeout:Timeout</c>.
/// </remarks>
public static class HttpResilience
{
  /// <summary>Configuration section of the blob storage client.</summary>
  public const string StorageSection = "Http:Resilience:Storage";

  /// <summary>Configuration section of the Solr clients.</summary>
  public const string SearchSection = "Http:Resilience:Search";

  /// <summary>Retries after the first attempt.</summary>
  public const int MaxRetries = 3;

  /// <summary>Whole-call timeout of the blob storage client (a 50 MB file).</summary>
  public static readonly TimeSpan StorageTotalTimeout = TimeSpan.FromSeconds(120);

  /// <summary>Per-attempt timeout of the blob storage client.</summary>
  public static readonly TimeSpan StorageAttemptTimeout = TimeSpan.FromSeconds(60);

  /// <summary>Whole-call timeout of every other client.</summary>
  public static readonly TimeSpan DefaultTotalTimeout = TimeSpan.FromSeconds(30);

  /// <summary>Per-attempt timeout of every other client.</summary>
  public static readonly TimeSpan DefaultAttemptTimeout = TimeSpan.FromSeconds(10);

  private static readonly HttpRequestOptionsKey<bool> NoRetryKey = new("Scrinium.Http.NoRetry");

  /// <summary>
  /// Adds the standard resilience handler to a typed or named client. The blob storage section
  /// (<see cref="StorageSection"/>) gets the longer storage timeouts; every other section the default ones.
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

    bool storage = string.Equals(section, StorageSection, StringComparison.OrdinalIgnoreCase);
    TimeSpan total = storage ? StorageTotalTimeout : DefaultTotalTimeout;
    TimeSpan attempt = storage ? StorageAttemptTimeout : DefaultAttemptTimeout;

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
  }
}