namespace Scrinium.Client.Api;

/// <summary>One uploader's count in <see cref="SearchFacets"/>.</summary>
/// <param name="PrincipalId">The uploader's principal id, as <see cref="SearchFilters.UploadedBy"/> takes it.</param>
/// <param name="DisplayName">The uploader's name ("Unknown user" when the principal is gone).</param>
/// <param name="IsMe"><c>true</c> for the caller, who is always listed.</param>
/// <param name="Count">How many documents they uploaded among the matches.</param>
public sealed record FacetUploader(string PrincipalId, string DisplayName, bool IsMe, long Count);