namespace Scrinium.Client.Api;

/// <summary>The answer of <c>POST /api/bundles/properties</c> (WORK-1).</summary>
/// <param name="Results">One result per document.</param>
/// <param name="MayNotOpen">How many of the changed documents the new assignee may not be able to open.</param>
public sealed record BulkPropertiesAnswer(IReadOnlyList<BulkPropertiesResult> Results, int MayNotOpen);