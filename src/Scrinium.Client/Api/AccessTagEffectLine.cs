namespace Scrinium.Client.Api;

/// <summary>One line of what adding or removing an Access tag changes (POC-5b, the "what changes" notice).</summary>
/// <param name="Kind"><c>caller_loses_sight</c>, <c>caller_loses</c>, <c>gets</c>, <c>already_has</c>, <c>loses</c> or <c>keeps</c>.</param>
/// <param name="Text">The line, e.g. "Coding gets Write while this tag is on".</param>
/// <param name="AboutCaller"><c>true</c> for a line about the user ("You will lose Write on this document"): shown first and emphasised.</param>
/// <param name="GroupName">The group the line is about, or <c>null</c>.</param>
/// <param name="Level">The level the line names, or <c>null</c>.</param>
/// <param name="Documents">How many documents the line counts (1 for one document).</param>
public sealed record AccessTagEffectLine(string Kind, string Text, bool AboutCaller, string? GroupName, string? Level, int Documents);