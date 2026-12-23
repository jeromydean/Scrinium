namespace Scrinium.Client.ViewModels;

/// <summary>One line of the "what changes" notice (POC-5b).</summary>
/// <param name="Text">The line, e.g. "Coding gets Write while this tag is on".</param>
/// <param name="IsAboutCaller"><c>true</c> for a line about the user ("You will lose Write on this document"): first and emphasised.</param>
public sealed record AccessTagNoticeLine(string Text, bool IsAboutCaller);