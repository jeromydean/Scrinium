namespace Scrinium.Client.Health;

/// <summary>A dead-letter retry waiting for the admin's confirmation (ADMIN-1).</summary>
/// <param name="Group">The reason's key, or <c>null</c> for every dead delivery.</param>
/// <param name="Count">How many deliveries it retries.</param>
public sealed record RetryChoice(string? Group, int Count)
{
  /// <summary>The question: "Retry 12 deliveries that failed with this reason?".</summary>
  public string Question => Group is null
    ? $"Retry all {HealthText.Deliveries(Count)} that could not be delivered?"
    : $"Retry {HealthText.Deliveries(Count)} that failed with this reason?";
}