namespace Scrinium.DocumentGenerator.Samples;

/// <summary>The fixed shape of one core document (documents 1 to 100, <see cref="SampleCore"/>).</summary>
/// <param name="Number">The document's number.</param>
/// <param name="Industry">Business or medical.</param>
/// <param name="Kind">What the document is.</param>
/// <param name="Format">The file format.</param>
/// <param name="Pages">How many pages (sheets, slides) it has.</param>
/// <param name="Group">The number of its bundle group's first document.</param>
/// <param name="Patient">For a medical document, the core patient's index (1 to 12); otherwise <c>null</c>.</param>
/// <param name="Scanned">Whether it is a scan with no text layer.</param>
public sealed record CoreEntry(int Number, SampleIndustry Industry, SampleKind Kind, SampleFormat Format, int Pages, int Group, int? Patient, bool Scanned);