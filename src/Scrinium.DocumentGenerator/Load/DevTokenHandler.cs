using System.Net.Http.Headers;
using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Load;

/// <summary>Sends one dev user's bearer token with every request (ADMIN-4).</summary>
public sealed class DevTokenHandler : DelegatingHandler
{
  private readonly ISeedTokenSource _tokens;
  private readonly SampleUploader _user;

  /// <summary>Creates the handler.</summary>
  /// <param name="tokens">Gives the user's token, renewed when due.</param>
  /// <param name="user">The dev user.</param>
  public DevTokenHandler(ISeedTokenSource tokens, SampleUploader user)
  {
    ArgumentNullException.ThrowIfNull(tokens);
    _tokens = tokens;
    _user = user;
  }

  /// <inheritdoc />
  /// <exception cref="HttpRequestException">The token couldn't be renewed, or the request failed.</exception>
  protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(request);
    string token;
    try
    {
      token = await _tokens.GetTokenAsync(_user, cancellationToken);
    }
    catch (InvalidOperationException exception)
    {
      // As a failed request, so the run counts it and goes on.
      throw new HttpRequestException(exception.Message, exception);
    }

    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    return await base.SendAsync(request, cancellationToken);
  }
}