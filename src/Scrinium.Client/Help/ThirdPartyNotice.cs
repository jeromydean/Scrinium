namespace Scrinium.Client.Help;

/// <summary>One license or notice text shipped with the app in <c>third-party/</c> (HELP-1).</summary>
/// <param name="Name">What the list shows, e.g. "avalonia.txt" or "Overview".</param>
/// <param name="Path">Where it is inside <c>third-party/</c>, e.g. "licenses/avalonia.txt".</param>
public sealed record ThirdPartyNotice(string Name, string Path);