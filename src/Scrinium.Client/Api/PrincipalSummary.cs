namespace Scrinium.Client.Api;

/// <summary>A person or group the access picker offers (<c>GET /api/principals</c>).</summary>
/// <param name="Id">The principal.</param>
/// <param name="Kind"><see cref="BundleAccessEntry.UserKind"/> or <see cref="BundleAccessEntry.GroupKind"/>.</param>
/// <param name="DisplayName">Its name.</param>
public sealed record PrincipalSummary(Guid Id, string Kind, string DisplayName);