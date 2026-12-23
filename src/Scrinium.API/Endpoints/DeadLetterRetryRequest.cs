namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>POST /api/admin/outbox/dead-letters/retry</c> (ADMIN-1): exactly one of the three.</summary>
/// <param name="Deliveries">The deliveries to retry.</param>
/// <param name="Group">A group's key: retry every dead delivery with that reason.</param>
/// <param name="All"><c>true</c>: retry every dead delivery.</param>
public sealed record DeadLetterRetryRequest(IReadOnlyList<DeadLetterKeyRequest>? Deliveries, string? Group, bool? All);