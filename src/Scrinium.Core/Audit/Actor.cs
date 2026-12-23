using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Audit;

/// <summary>
/// Who did something and from where (AUDIT-0): the principal (a person, a machine client or a Scrinium
/// process's own service principal), its kind, and for people and machines the OAuth client and the IP address.
/// </summary>
public sealed record Actor
{
  /// <summary>The longest client id kept; a longer one is cut.</summary>
  public const int MaxClientIdLength = 255;

  /// <summary>The longest IP address text (an IPv6 address with an IPv4 tail and a zone fits).</summary>
  public const int MaxIpAddressLength = 64;

  /// <summary>Creates an actor.</summary>
  /// <param name="principalId">The acting principal.</param>
  /// <param name="kind">What the principal is.</param>
  /// <param name="clientId">The OAuth client (<c>azp</c>), or <c>null</c>; always <c>null</c> for system work. Cut to <see cref="MaxClientIdLength"/>.</param>
  /// <param name="ipAddress">The caller's IP address, or <c>null</c>; always <c>null</c> for system work.</param>
  /// <exception cref="ArgumentNullException"><paramref name="principalId"/> is null.</exception>
  /// <exception cref="ArgumentException">
  /// <paramref name="kind"/> is not defined, system work has a client id or IP address, or the IP address is too long.
  /// </exception>
  public Actor(Identity principalId, ActorKind kind, string? clientId, string? ipAddress)
  {
    ArgumentNullException.ThrowIfNull(principalId);
    if (!Enum.IsDefined(kind))
    {
      throw new ArgumentException("Unknown actor kind.", nameof(kind));
    }

    clientId = string.IsNullOrWhiteSpace(clientId) ? null : clientId.Trim();
    ipAddress = string.IsNullOrWhiteSpace(ipAddress) ? null : ipAddress.Trim();
    if (kind == ActorKind.System && (clientId is not null || ipAddress is not null))
    {
      throw new ArgumentException("System work has no client id or IP address.", nameof(kind));
    }

    if (ipAddress is { Length: > MaxIpAddressLength })
    {
      throw new ArgumentException("The IP address is too long.", nameof(ipAddress));
    }

    PrincipalId = principalId;
    Kind = kind;
    ClientId = clientId is { Length: > MaxClientIdLength } ? clientId[..MaxClientIdLength] : clientId;
    IpAddress = ipAddress;
  }

  /// <summary>The acting principal.</summary>
  public Identity PrincipalId { get; }

  /// <summary>What the principal is.</summary>
  public ActorKind Kind { get; }

  /// <summary>The OAuth client (<c>azp</c>), or <c>null</c> (always for system work).</summary>
  public string? ClientId { get; }

  /// <summary>The caller's IP address, or <c>null</c> (always for system work).</summary>
  public string? IpAddress { get; }

  /// <summary>A Scrinium process doing its own work, as its own service principal.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="principalId"/> is null.</exception>
  public static Actor ForSystem(Identity principalId) => new(principalId, ActorKind.System, null, null);
}