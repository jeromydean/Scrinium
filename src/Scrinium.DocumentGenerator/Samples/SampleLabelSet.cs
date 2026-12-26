namespace Scrinium.DocumentGenerator.Samples;

/// <summary>The names of what a sample document's new bundle is labelled with (see <see cref="SampleLabels"/>).</summary>
/// <param name="TypeName">The document type, or <c>null</c> for a bundle without one.</param>
/// <param name="TagNames">The Tags.</param>
/// <param name="AccessTagNames">The Access tags.</param>
public sealed record SampleLabelSet(string? TypeName, IReadOnlyList<string> TagNames, IReadOnlyList<string> AccessTagNames);