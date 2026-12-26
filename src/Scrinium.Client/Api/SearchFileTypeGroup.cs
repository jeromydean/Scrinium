namespace Scrinium.Client.Api;

/// <summary>File types filtered together (UI-46), e.g. every spreadsheet format. The API's facets count the same groups.</summary>
/// <param name="Key">The group's key in the API, e.g. <c>excel</c>.</param>
/// <param name="Label">The name shown.</param>
/// <param name="Types">The file types in the group.</param>
public sealed record SearchFileTypeGroup(string Key, string Label, IReadOnlyList<SearchFileType> Types);