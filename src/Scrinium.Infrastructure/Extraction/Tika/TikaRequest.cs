using System.Net.Http.Headers;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Infrastructure.Extraction.Tika;

/// <summary>
/// Sends a file to a Tika route as the raw body of a <c>PUT</c>, once (<see cref="HttpResilience.DisableRetry"/>), and
/// returns the status and body. Shared by <see cref="TikaExtractor"/> and <see cref="TikaOcr"/>, which each decide what
/// a status means.
/// </summary>
internal static class TikaRequest
{
  /// <summary>The longest part of an error body that is logged.</summary>
  public const int MaxLoggedBodyLength = 500;

  /// <summary>Sends the file and reads the whole answer. The caller keeps ownership of <paramref name="content"/>.</summary>
  /// <exception cref="HttpRequestException">Tika couldn't be reached.</exception>
  public static async Task<TikaAnswer> SendAsync(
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
          return new TikaAnswer(response.StatusCode, text);
        }
      }
      finally
      {
        // Detach the content so disposing the request leaves the caller's stream open.
        request.Content = null;
      }
    }
  }
}