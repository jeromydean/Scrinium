namespace Scrinium.API.Endpoints;

/// <summary>A file type group's count (UI-46).</summary>
/// <param name="Group">The group: <c>pdf</c>, <c>word</c>, <c>excel</c>, <c>powerpoint</c> or <c>images</c>.</param>
/// <param name="Count">How many documents have a file of any of the group's types.</param>
public sealed record FacetFileTypeGroupResponse(string Group, long Count);