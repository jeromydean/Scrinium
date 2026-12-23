using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Who did something, from the caller's point of view (UI-14): the API says "you" or "someone else" and never
/// sends another principal's id.
/// </summary>
public static class PersonRelation
{
  /// <summary>The caller did it.</summary>
  public const string You = "you";

  /// <summary>Someone other than the caller did it.</summary>
  public const string SomeoneElse = "someone_else";

  /// <summary>Returns <see cref="You"/> when <paramref name="principalId"/> is the caller's, else <see cref="SomeoneElse"/>.</summary>
  /// <param name="principalId">The stored principal.</param>
  /// <param name="callerId">The caller's principal.</param>
  public static string For(Identity principalId, Identity callerId) =>
    principalId == callerId ? You : SomeoneElse;
}