using System.Net;

namespace Scrinium.Client;

/// <summary>
/// <see cref="IScriniumApiClient"/> over HTTP. The <see cref="HttpClient.BaseAddress"/> must be the
/// API's address ending with <c>/</c> (use <see cref="BaseAddress.Create"/>).
/// </summary>
public sealed class ScriniumApiClient : IScriniumApiClient
{
  // The API has no anonymous endpoint; an unauthenticated search answers 401 when the API is up.
  private const string ProbePath = "api/search?limit=1";

  private readonly HttpClient _httpClient;

  public ScriniumApiClient(HttpClient httpClient)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    _httpClient = httpClient;
  }

  public async Task<ApiStatus> ProbeAsync(CancellationToken ct = default)
  {
    try
    {
      using (HttpResponseMessage response = await _httpClient.GetAsync(ProbePath, ct))
      {
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
          return ApiStatus.SignInRequired;
        }

        return response.IsSuccessStatusCode ? ApiStatus.Reachable : ApiStatus.Error;
      }
    }
    catch (HttpRequestException)
    {
      return ApiStatus.Unreachable;
    }
    catch (TaskCanceledException) when (!ct.IsCancellationRequested)
    {
      // Not the caller's cancellation: the HttpClient timed out.
      return ApiStatus.Unreachable;
    }
  }
}