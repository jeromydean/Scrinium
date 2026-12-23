namespace Scrinium.Client.Api;

/// <summary>The answer to a properties save (POC-5).</summary>
/// <param name="Properties">The saved values, or after a conflict the current ones.</param>
/// <param name="IsConflict"><c>true</c> when the version was stale (412) and nothing was saved.</param>
public sealed record BundlePropertiesSave(BundleProperties Properties, bool IsConflict);