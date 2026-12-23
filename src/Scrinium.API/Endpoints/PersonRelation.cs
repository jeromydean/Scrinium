namespace Scrinium.API.Endpoints;

/// <summary>
/// Who did something, from the caller's point of view (UI-14): only subjects are stored and no directory
/// lookup exists yet, so the API says "you" or "someone else" and never sends another person's subject.
/// </summary>
public static class PersonRelation
{
  /// <summary>The caller did it.</summary>
  public const string You = "you";

  /// <summary>Someone other than the caller did it.</summary>
  public const string SomeoneElse = "someone_else";

  /// <summary>Returns <see cref="You"/> when <paramref name="subject"/> is the caller's, else <see cref="SomeoneElse"/>.</summary>
  /// <param name="subject">The stored subject.</param>
  /// <param name="callerSubject">The caller's subject, or <c>null</c> when the token has none.</param>
  public static string For(string subject, string? callerSubject) =>
    callerSubject is not null && string.Equals(subject, callerSubject, StringComparison.Ordinal) ? You : SomeoneElse;
}