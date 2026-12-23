namespace Scrinium.API.Endpoints;

/// <summary>One line of what adding or removing Access tags changes (POC-5b).</summary>
/// <param name="Kind"><c>caller_loses_sight</c>, <c>caller_loses</c>, <c>gets</c>, <c>already_has</c>, <c>loses</c> or <c>keeps</c>.</param>
/// <param name="Text">The line to show, e.g. "Coding gets Write while this tag is on" (or "… on 38 documents" in bulk).</param>
/// <param name="AboutCaller">Whether the line is about the caller (shown first and emphasised).</param>
/// <param name="GroupName">The group's name; <c>null</c> for lines about the caller.</param>
/// <param name="Level">The level the line names (<c>read</c>, <c>write</c>, …), or <c>null</c>.</param>
/// <param name="Documents">On how many documents it happens (1 for one document).</param>
public sealed record AccessTagEffectLineResponse(string Kind, string Text, bool AboutCaller, string? GroupName, string? Level, int Documents);