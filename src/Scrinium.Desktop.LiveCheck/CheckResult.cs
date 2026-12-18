namespace Scrinium.Desktop.LiveCheck;

/// <summary>The outcome of one live check.</summary>
/// <param name="Name">The check's name.</param>
/// <param name="Passed"><c>true</c> when the check passed.</param>
/// <param name="Message">The check's description when it passed; why it failed otherwise.</param>
public sealed record CheckResult(string Name, bool Passed, string Message);