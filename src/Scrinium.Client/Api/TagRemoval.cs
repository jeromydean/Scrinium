namespace Scrinium.Client.Api;

/// <summary>What removing a tag from a document answers (POC-5b): removing an Access tag may take the user's own access.</summary>
/// <param name="CallerLevel">The user's level on the document afterwards (<see cref="AccessLevels"/>), or <c>null</c> when they can no longer see it.</param>
/// <param name="CanUndo">Whether the user may add the tag back.</param>
public sealed record TagRemoval(string? CallerLevel, bool CanUndo);