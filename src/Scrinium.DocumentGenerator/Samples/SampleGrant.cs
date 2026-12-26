namespace Scrinium.DocumentGenerator.Samples;

/// <summary>What a sample Access tag gives one group.</summary>
/// <param name="Group">The group.</param>
/// <param name="Level">The level as the API spells it: <c>read</c> or <c>write</c>.</param>
/// <param name="KeepReadAfterHandOff">Whether the group keeps Read when the tag is removed.</param>
public sealed record SampleGrant(SampleGroup Group, string Level, bool KeepReadAfterHandOff = false);