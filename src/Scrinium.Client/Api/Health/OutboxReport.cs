namespace Scrinium.Client.Api.Health;

/// <summary>What <c>GET /api/admin/outbox</c> returns (ADMIN-1).</summary>
/// <param name="Consumers">Each consumer's queue.</param>
/// <param name="DeadLetterGroups">The dead deliveries by reason, largest group first.</param>
public sealed record OutboxReport(IReadOnlyList<OutboxConsumer> Consumers, IReadOnlyList<DeadLetterGroup> DeadLetterGroups);