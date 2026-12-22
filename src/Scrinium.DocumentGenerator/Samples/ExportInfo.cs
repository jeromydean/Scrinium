namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// An export folder's <c>export.json</c>: which set it holds, so a later run with the same seed and scan share resumes
/// (and can extend it to a larger count) and one with other values is refused.
/// </summary>
/// <param name="Seed">The set's seed.</param>
/// <param name="ScanShare">The scan share.</param>
/// <param name="Generator">The generator's version.</param>
public sealed record ExportInfo(int Seed, double ScanShare, string Generator);