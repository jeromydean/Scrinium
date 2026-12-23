namespace Scrinium.Core.Outbox;

/// <summary>The payload of <c>OutboxDeliveriesRetried</c> (ADMIN-1): how many dead deliveries an admin retried, and how they were chosen.</summary>
/// <param name="Count">How many deliveries were made claimable again.</param>
/// <param name="ChosenBy"><c>ids</c>, <c>group</c> or <c>all</c>.</param>
/// <param name="Group">The group's key when chosen by group, else <c>null</c>.</param>
public sealed record DeadLettersRetried(int Count, string ChosenBy, string? Group);