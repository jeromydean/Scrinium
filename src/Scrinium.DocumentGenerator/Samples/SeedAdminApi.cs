using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>Sends requests to the API as the dev user <c>admin</c>, or as the one asked for.</summary>
/// <param name="api">The client for the API, with its base address set.</param>
/// <param name="tokens">The dev users' tokens.</param>
internal sealed class SeedAdminApi(HttpClient api, ISeedTokenSource tokens)
{
  /// <summary>Sends one request, with <paramref name="body"/> as JSON when there is one; the caller disposes the answer.</summary>
  public Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken) =>
    SendAsync(SampleUploader.Admin, method, path, body, cancellationToken);

  /// <summary>Sends one request as <paramref name="sender"/>; the caller disposes the answer.</summary>
  public async Task<HttpResponseMessage> SendAsync(SampleUploader sender, HttpMethod method, string path, object? body, CancellationToken cancellationToken)
  {
    using (HttpRequestMessage request = new(method, new Uri(path, UriKind.Relative)))
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await tokens.GetTokenAsync(sender, cancellationToken));
      request.Content = body is null ? null : JsonContent.Create(body, body.GetType());
      return await api.SendAsync(request, cancellationToken);
    }
  }

  /// <summary>Sends one request and reads its JSON answer.</summary>
  /// <exception cref="HttpRequestException">The API didn't answer, or not with success.</exception>
  /// <exception cref="InvalidOperationException">The answer was empty.</exception>
  public Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken) =>
    SendAsync<T>(SampleUploader.Admin, method, path, body, cancellationToken);

  /// <summary>Sends one request as <paramref name="sender"/> and reads its JSON answer.</summary>
  /// <exception cref="HttpRequestException">The API didn't answer, or not with success.</exception>
  /// <exception cref="InvalidOperationException">The answer was empty.</exception>
  public async Task<T> SendAsync<T>(SampleUploader sender, HttpMethod method, string path, object? body, CancellationToken cancellationToken)
  {
    using (HttpResponseMessage response = await SendAsync(sender, method, path, body, cancellationToken))
    {
      if (!response.IsSuccessStatusCode)
      {
        string detail = await response.Content.ReadAsStringAsync(cancellationToken);
        throw new HttpRequestException(method + " " + path + " answered " + (int)response.StatusCode + ": " + detail, null, response.StatusCode);
      }

      return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
        ?? throw new InvalidOperationException(method + " " + path + " answered without a body.");
    }
  }
}