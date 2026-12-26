namespace Scrinium.Client.Api;

/// <summary>A list of tags, document types or statuses with the <c>ETag</c> the server sent for it.</summary>
/// <typeparam name="T">The entry type.</typeparam>
/// <param name="Items">The entries, archived ones included.</param>
/// <param name="ETag">The list's entity tag, sent back as <c>If-None-Match</c>; <c>null</c> when the server sent none.</param>
public sealed record MetadataList<T>(IReadOnlyList<T> Items, string? ETag);