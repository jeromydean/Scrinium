namespace Scrinium.Client.Api;

/// <summary>One result of <c>POST /api/bundles/tags</c> as sent; checked before it becomes a <see cref="BulkTagsResult"/>.</summary>
internal sealed record BulkTagsWire(Guid BundleId, string? Outcome, IReadOnlyList<Guid>? Added, IReadOnlyList<Guid>? Removed, string? Reason);