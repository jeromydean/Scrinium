using Scrinium.Core.Models;
using Scrinium.Core.Security;

namespace Scrinium.Core.Metadata;

/// <summary>
/// Decides whether a caller may add or remove one tag on one document (POC-5, decision 9). Every tag change asks
/// it, and the client shows only what it allows, so the rules have one home: in POC-5 Write or above allows
/// both; POC-5b (SEC-5a) adds per-tag delegation here (e.g. Intake may add "Coding", Coding may remove it), and
/// SEC-5 the Manage rule for restricting tags. Pure.
/// </summary>
public static class TagChangePolicy
{
  /// <summary>The reason given to a caller without Write.</summary>
  public const string ReadOnlyReason = "You can view this document but not change it.";

  /// <summary>Decides on <paramref name="change"/> of <paramref name="tag"/> for a caller holding <paramref name="callerLevel"/> on the document.</summary>
  /// <param name="tag">The tag.</param>
  /// <param name="change">Adding or removing it.</param>
  /// <param name="callerLevel">The caller's level on the document, or <c>null</c> when they have none.</param>
  /// <param name="callerTokens">The caller's tokens (POC-5b's delegation will match them).</param>
  /// <exception cref="ArgumentNullException"><paramref name="tag"/> or <paramref name="callerTokens"/> is null.</exception>
  public static TagChangeDecision Allows(Tag tag, TagChange change, AccessLevel? callerLevel, IReadOnlyCollection<string> callerTokens)
  {
    ArgumentNullException.ThrowIfNull(tag);
    ArgumentNullException.ThrowIfNull(callerTokens);
    return AccessDecision.Allows(callerLevel, AccessLevel.Write) ? TagChangeDecision.Allow : TagChangeDecision.Refuse(ReadOnlyReason);
  }
}