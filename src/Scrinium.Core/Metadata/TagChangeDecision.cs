namespace Scrinium.Core.Metadata;

/// <summary><see cref="TagChangePolicy"/>'s answer: allowed, or refused with the reason people are shown.</summary>
/// <param name="Allowed">Whether the change is allowed.</param>
/// <param name="Reason">Why it is refused, for a 403 and a tooltip; <c>null</c> when allowed.</param>
public sealed record TagChangeDecision(bool Allowed, string? Reason)
{
  /// <summary>Allowed.</summary>
  public static TagChangeDecision Allow { get; } = new(true, null);

  /// <summary>Refused with <paramref name="reason"/>.</summary>
  public static TagChangeDecision Refuse(string reason) => new(false, reason);
}