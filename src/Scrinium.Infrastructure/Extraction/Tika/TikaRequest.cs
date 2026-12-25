using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Polly.CircuitBreaker;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Infrastructure.Extraction.Tika;

/// <summary>
/// Sends a file to a Tika route as the raw body of a <c>PUT</c> (<see cref="HttpResilience.DisableRetry"/>) and
/// returns the status and body. Only a 429, with which Tika says that every fork is busy before it parses anything, is
/// sent again, for up to <see cref="BusyWait"/>. Shared by <see cref="TikaExtractor"/> and <see cref="TikaOcr"/>, which
/// each decide what any other status means.
/// </summary>
internal static class TikaRequest
{
  /// <summary>The longest part of an error body that is logged.</summary>
  public const int MaxLoggedBodyLength = 500;

  /// <summary>
  /// How long after the first try a full Tika is still asked again. With it an OCR page's two reads (45 s + 90 s each) and its
  /// straightening (2 min) fit, after a third of the lease, in <c>ProcessingOptions.LeaseDuration</c> (10 minutes).
  /// </summary>
  public static readonly TimeSpan BusyWait = TimeSpan.FromSeconds(45);

  /// <summary>The wait after a 429 without a usable <c>Retry-After</c>.</summary>
  public static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromSeconds(1);

  /// <summary>The longest wait between two tries, whatever <c>Retry-After</c> says.</summary>
  public static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(15);

  /// <summary>
  /// Sends the file from its current position and reads the whole answer. The caller keeps ownership of
  /// <paramref name="content"/>.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="content"/> can't seek, so it couldn't be sent again.</exception>
  /// <exception cref="ExtractorBusyException">Tika was still full after <see cref="BusyWait"/>.</exception>
  /// <exception cref="HttpRequestException">Tika couldn't be reached, or the circuit breaker is open after earlier failures.</exception>
  public static async Task<TikaAnswer> SendAsync(
    HttpClient client,
    string path,
    Stream content,
    MediaTypeHeaderValue contentType,
    string accept,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    if (!content.CanSeek)
    {
      throw new ArgumentException("The content must be seekable, so it can be sent again when Tika is busy.", nameof(content));
    }

    long start = content.Position;
    long firstTry = timeProvider.GetTimestamp();
    while (true)
    {
      content.Position = start;
      (TikaAnswer answer, RetryConditionHeaderValue? retryAfter) = await SendOnceAsync(client, path, content, contentType, accept, ct);
      if (answer.Status != HttpStatusCode.TooManyRequests)
      {
        return answer;
      }

      TimeSpan wait = WaitFor(retryAfter, timeProvider.GetUtcNow());
      if (timeProvider.GetElapsedTime(firstTry) + wait > BusyWait)
      {
        throw new ExtractorBusyException(string.Create(CultureInfo.InvariantCulture, $"Tika was still busy (429) on {path} after {BusyWait.TotalSeconds} s."));
      }

      await Task.Delay(wait, timeProvider, ct);
    }
  }

  private static async Task<(TikaAnswer Answer, RetryConditionHeaderValue? RetryAfter)> SendOnceAsync(
    HttpClient client,
    string path,
    Stream content,
    MediaTypeHeaderValue contentType,
    string accept,
    CancellationToken ct)
  {
    using (HttpRequestMessage request = new(HttpMethod.Put, path))
    {
      // Not disposed: disposing a StreamContent disposes the caller's stream, and the caller owns it.
      StreamContent body = new(content);
      body.Headers.ContentType = contentType;
      request.Content = body;
      request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
      HttpResilience.DisableRetry(request);

      try
      {
        using (HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct))
        {
          string text = await response.Content.ReadAsStringAsync(ct);
          return (new TikaAnswer(response.StatusCode, text), response.Headers.RetryAfter);
        }
      }
      catch (BrokenCircuitException ex)
      {
        // Tika failed too often and isn't called for a few seconds: the same as an unreachable Tika to every caller.
        throw new HttpRequestException("Tika failed too often and is not called for a moment.", ex);
      }
      finally
      {
        // Detach the content so disposing the request leaves the caller's stream open.
        request.Content = null;
      }
    }
  }

  // Retry-After as seconds or a date, at most MaxRetryAfter; the default when it is missing, invalid or already over.
  private static TimeSpan WaitFor(RetryConditionHeaderValue? retryAfter, DateTimeOffset now)
  {
    TimeSpan? wait = retryAfter?.Delta ?? (retryAfter?.Date - now);
    if (wait is not { } asked || asked <= TimeSpan.Zero)
    {
      return DefaultRetryAfter;
    }

    return asked < MaxRetryAfter ? asked : MaxRetryAfter;
  }
}