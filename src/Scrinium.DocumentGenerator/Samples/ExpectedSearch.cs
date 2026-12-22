namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// A planted search target, as written to <c>expected-searches.json</c>: the search text, what it tests, the
/// documents it should find (and nothing else in the set), and on which pages.
/// </summary>
/// <param name="Query">The search text.</param>
/// <param name="Kind">
/// What it tests: <c>word</c> (a needle in a text PDF), <c>phrase</c>, <c>accent</c> (accent folding), <c>ocr</c> (only on a
/// scanned page), <c>converted</c> (only in an Office or text file), <c>patient</c> or <c>code</c> (a medical code or drug).
/// </param>
/// <param name="Documents">The documents' numbers.</param>
/// <param name="Pages">For each document, the pages that hold the text.</param>
public sealed record ExpectedSearch(string Query, string Kind, IReadOnlyList<int> Documents, IReadOnlyDictionary<int, IReadOnlyList<int>> Pages);