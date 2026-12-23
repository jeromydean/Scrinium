namespace Scrinium.API.Endpoints;

/// <summary>Names one dead delivery in a retry request (ADMIN-1).</summary>
/// <param name="MessageId">Its event's id.</param>
/// <param name="Consumer">The consumer it was for.</param>
public sealed record DeadLetterKeyRequest(Guid MessageId, string? Consumer);