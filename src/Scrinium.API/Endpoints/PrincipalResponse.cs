using Scrinium.Core.Models;

namespace Scrinium.API.Endpoints;

/// <summary>A user or group as the principal picker shows it.</summary>
/// <param name="Id">The principal.</param>
/// <param name="Kind"><c>user</c> or <c>group</c>.</param>
/// <param name="DisplayName">Its name, or its provider id when it has none.</param>
public sealed record PrincipalResponse(Guid Id, string Kind, string DisplayName)
{
  /// <summary>Maps a principal to JSON.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="principal"/> is null.</exception>
  public static PrincipalResponse From(Principal principal)
  {
    ArgumentNullException.ThrowIfNull(principal);
    return new PrincipalResponse(principal.Id.Value, AccessLevelNames.Of(principal.Kind), string.IsNullOrWhiteSpace(principal.DisplayName) ? principal.ExternalId : principal.DisplayName);
  }
}