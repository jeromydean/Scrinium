namespace Scrinium.API.Endpoints;

/// <summary>An uploader option's count, with the name to show.</summary>
/// <param name="PrincipalId">The uploader's principal id, the value of the <c>uploadedBy</c> filter.</param>
/// <param name="DisplayName">The principal's display name, or "Unknown user" when there is no such principal.</param>
/// <param name="IsMe">Whether the uploader is the caller (the client shows "Me").</param>
/// <param name="Count">How many documents match with this uploader.</param>
public sealed record FacetUploaderResponse(string PrincipalId, string DisplayName, bool IsMe, long Count);