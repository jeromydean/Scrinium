namespace Scrinium.Core.Security;

/// <summary>
/// A membership source (such as Keycloak's admin API) could not say which groups a user belongs to. The
/// request is refused (503) rather than decided on stale memberships: access fails closed.
/// </summary>
public sealed class MembershipUnavailableException : Exception
{
  /// <summary>Creates the exception.</summary>
  public MembershipUnavailableException()
  {
  }

  /// <summary>Creates the exception with a message.</summary>
  public MembershipUnavailableException(string message)
    : base(message)
  {
  }

  /// <summary>Creates the exception with a message and its cause.</summary>
  public MembershipUnavailableException(string message, Exception innerException)
    : base(message, innerException)
  {
  }
}