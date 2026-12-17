using System.Net.Http.Headers;

namespace Scrinium.Client.Authentication;

/// <summary>Adds the signed-in user's access token to each request; adds nothing when nobody is signed in.</summary>
public sealed class BearerTokenHandler : DelegatingHandler
{
  private const string Scheme = "Bearer";

  private readonly ITokenStore _tokenStore;

  public BearerTokenHandler(ITokenStore tokenStore)
  {
    ArgumentNullException.ThrowIfNull(tokenStore);
    _tokenStore = tokenStore;
  }

  protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(request);

    if (_tokenStore.Current is { } session)
    {
      request.Headers.Authorization = new AuthenticationHeaderValue(Scheme, session.AccessToken);
    }

    return base.SendAsync(request, cancellationToken);
  }
}