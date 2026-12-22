namespace Scrinium.DocumentGenerator.Samples;

/// <summary>A line planted on one page of one core document, and the search that should find it there.</summary>
/// <param name="Number">The document's number.</param>
/// <param name="Page">The page (sheet, slide), from 1.</param>
/// <param name="Line">The line added to the page, before its footer.</param>
/// <param name="Query">The search text that should find the document.</param>
public sealed record SamplePlant(int Number, int Page, string Line, string Query);