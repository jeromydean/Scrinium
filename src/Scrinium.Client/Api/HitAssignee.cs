namespace Scrinium.Client.Api;

/// <summary>Whom a search hit's document is assigned to (WORK-1).</summary>
/// <param name="Id">The person's or group's principal id.</param>
/// <param name="Kind"><see cref="BundleAccessEntry.UserKind"/> or <see cref="BundleAccessEntry.GroupKind"/>.</param>
/// <param name="DisplayName">Its name.</param>
public sealed record HitAssignee(Guid Id, string Kind, string DisplayName);