namespace Scrinium.Client.Api;

/// <summary>One assignee's count in <see cref="SearchFacets"/> (WORK-1).</summary>
/// <param name="PrincipalId">The person or group, or <c>null</c> for "Unassigned".</param>
/// <param name="Kind"><see cref="BundleAccessEntry.UserKind"/>, <see cref="BundleAccessEntry.GroupKind"/>, or <c>null</c> for "Unassigned".</param>
/// <param name="DisplayName">The name, or <c>null</c> for "Unassigned".</param>
/// <param name="IsMe"><c>true</c> for the caller, who is always listed.</param>
/// <param name="IsMyGroup"><c>true</c> for one of the caller's groups.</param>
/// <param name="Count">How many documents are assigned to them among the matches.</param>
public sealed record FacetAssignee(string? PrincipalId, string? Kind, string? DisplayName, bool IsMe, bool IsMyGroup, long Count);