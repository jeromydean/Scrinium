using System.Globalization;
using System.Security.Claims;
using Microsoft.Extensions.Options;
using Scrinium.Core.Security;

namespace Scrinium.API.Authentication;

/// <summary>
/// Resolves an authenticated request's caller into <see cref="CurrentPrincipal"/>, after authentication and
/// before authorization. When the membership source is down it answers 503 with <c>Retry-After</c> (fail closed).
/// </summary>
public sealed partial class CurrentPrincipalMiddleware
{
  /// <summary>The <c>Retry-After</c> seconds of a 503 when memberships can't be read.</summary>
  public const int RetryAfterSeconds = 30;

  /// <summary>The 503 detail when memberships can't be read.</summary>
  public const string MembershipUnavailableDetail = "Group memberships can't be checked right now; try again shortly.";

  private readonly RequestDelegate _next;
  private readonly ILogger<CurrentPrincipalMiddleware> _logger;

  /// <summary>Creates the middleware.</summary>
  public CurrentPrincipalMiddleware(RequestDelegate next, ILogger<CurrentPrincipalMiddleware> logger)
  {
    ArgumentNullException.ThrowIfNull(next);
    ArgumentNullException.ThrowIfNull(logger);
    _next = next;
    _logger = logger;
  }

  /// <summary>Resolves the caller, then runs the rest of the pipeline.</summary>
  public async Task InvokeAsync(HttpContext context, CurrentPrincipal current, PrincipalResolver resolver, IOptions<ScriniumAuthenticationOptions> options)
  {
    ArgumentNullException.ThrowIfNull(context);
    ArgumentNullException.ThrowIfNull(current);
    ArgumentNullException.ThrowIfNull(resolver);
    ArgumentNullException.ThrowIfNull(options);

    if (context.User.Identity?.IsAuthenticated == true)
    {
      List<Claim> claims = context.User.Claims.ToList();

      // The scheme already validated the issuer against this provider.
      IdentityProviderOptions? provider = ProviderSchemes.FindByIssuer(TokenRules.First(claims, "iss"), options.Value.Providers);
      if (provider is not null)
      {
        try
        {
          current.Set(await resolver.ResolveAsync(claims, provider, context.RequestAborted), TokenRules.FindClientId(claims));
        }
        catch (MembershipUnavailableException ex)
        {
          LogMembershipUnavailable(_logger, ex);
          context.Response.Headers.RetryAfter = RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
          await Results.Problem(MembershipUnavailableDetail, statusCode: StatusCodes.Status503ServiceUnavailable).ExecuteAsync(context);
          return;
        }
      }
    }

    await _next(context);
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "A request was refused because group memberships could not be read")]
  private static partial void LogMembershipUnavailable(ILogger logger, Exception exception);
}