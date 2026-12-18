namespace Scrinium.Client.Authentication;

/// <summary>Gives the access token to send with an API call, renewing it first when it is about to expire.</summary>
public interface IAccessTokenSource
{
  /// <summary>Returns a usable access token, or <c>null</c> when nobody is signed in or the session has ended.</summary>
  /// <param name="ct">Cancels waiting for a renewal.</param>
  Task<string?> GetAccessTokenAsync(CancellationToken ct = default);
}