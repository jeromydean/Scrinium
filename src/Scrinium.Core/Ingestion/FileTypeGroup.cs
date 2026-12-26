namespace Scrinium.Core.Ingestion;

/// <summary>Accepted formats people think of as one kind of file (UI-46), e.g. every spreadsheet format.</summary>
/// <param name="Key">The group's name in the API, e.g. <c>excel</c>.</param>
/// <param name="ContentTypes">The content types in the group.</param>
public sealed record FileTypeGroup(string Key, IReadOnlyList<string> ContentTypes);