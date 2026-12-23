using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Scrinium.API.Authentication;

/// <summary>
/// Authenticates nobody: the scheme for a bearer token whose issuer is not a configured provider (or that is
/// not a JWT). Its challenge answers 401 like a rejected token.
/// </summary>
public sealed class UnknownIssuerHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
  // A one-line raw literal can't end in a quote, so the trailing space is trimmed off.
  private static readonly string WwwAuthenticate = """Bearer error="invalid_token", error_description="unknown issuer" """.TrimEnd();

  /// <summary>Creates the handler.</summary>
  public UnknownIssuerHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : base(options, logger, encoder)
  {
  }

  /// <inheritdoc />
  protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
    Task.FromResult(AuthenticateResult.Fail("The token's issuer is not a configured identity provider."));

  /// <inheritdoc />
  protected override Task HandleChallengeAsync(AuthenticationProperties properties)
  {
    Response.StatusCode = StatusCodes.Status401Unauthorized;
    Response.Headers.WWWAuthenticate = WwwAuthenticate;
    return Task.CompletedTask;
  }
}