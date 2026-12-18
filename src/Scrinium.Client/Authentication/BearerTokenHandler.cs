using System.Net.Http.Headers;

namespace Scrinium.Client.Authentication;

/// <summary>
/// Adds the signed-in user's access token to each request, renewed first when it is about to
/// expire; adds nothing when nobody is signed in.
/// </summary>
public sealed class BearerTokenHandler : DelegatingHandler
{
  private const string Scheme = "Bearer";

  private readonly IAccessTokenSource _tokenSource;

  public BearerTokenHandler(IAccessTokenSource tokenSource)
  {
    ArgumentNullException.ThrowIfNull(tokenSource);
    _tokenSource = tokenSource;
  }

  protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(request);

    if (await _tokenSource.GetAccessTokenAsync(cancellationToken) is { } accessToken)
    {
      request.Headers.Authorization = new AuthenticationHeaderValue(Scheme, accessToken);
    }

    return await base.SendAsync(request, cancellationToken);
  }
}