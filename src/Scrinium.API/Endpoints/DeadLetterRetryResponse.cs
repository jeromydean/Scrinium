namespace Scrinium.API.Endpoints;

/// <summary>The answer of <c>POST /api/admin/outbox/dead-letters/retry</c> (ADMIN-1).</summary>
/// <param name="Retried">How many deliveries were made claimable again.</param>
public sealed record DeadLetterRetryResponse(int Retried);