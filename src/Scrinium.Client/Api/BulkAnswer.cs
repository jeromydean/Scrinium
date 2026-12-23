namespace Scrinium.Client.Api;

/// <summary>The wire shape of a bulk answer: one result per document.</summary>
/// <typeparam name="T">The wire shape of one result.</typeparam>
/// <param name="Results">The results, or <c>null</c> when the answer lacks them.</param>
internal sealed record BulkAnswer<T>(IReadOnlyList<T>? Results);