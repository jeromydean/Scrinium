namespace Scrinium.Client.Api;

/// <summary>A person or group a document is assigned to, or may be assigned to (WORK-1, <c>GET /api/bundles/{id}/assignees</c>).</summary>
/// <param name="Id">The principal.</param>
/// <param name="Kind"><see cref="BundleAccessEntry.UserKind"/> or <see cref="BundleAccessEntry.GroupKind"/>.</param>
/// <param name="DisplayName">Its name.</param>
/// <param name="IsMe"><c>true</c> for the signed-in user.</param>
/// <param name="MayOpen">Whether the document's access list lets them open it; <c>null</c> when the caller may not know (no Write).</param>
public sealed record BundleAssignee(Guid Id, string Kind, string DisplayName, bool IsMe = false, bool? MayOpen = null);