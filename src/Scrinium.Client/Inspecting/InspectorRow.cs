namespace Scrinium.Client.Inspecting;

/// <summary>One label and value line of the inspector, e.g. "Pages" and "12".</summary>
/// <param name="Label">The label, e.g. "Author".</param>
/// <param name="Value">The value as shown.</param>
public sealed record InspectorRow(string Label, string Value);