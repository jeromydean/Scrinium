namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/admin/outbox</c> (ADMIN-1).</summary>
/// <param name="Consumers">Each consumer's queue.</param>
/// <param name="DeadLetterGroups">The dead deliveries by reason, largest group first.</param>
public sealed record OutboxResponse(IReadOnlyList<OutboxConsumerResponse> Consumers, IReadOnlyList<DeadLetterGroupResponse> DeadLetterGroups);