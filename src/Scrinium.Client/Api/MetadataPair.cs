namespace Scrinium.Client.Api;

/// <summary>One stored metadata pair, e.g. <c>title</c> = "Lease agreement".</summary>
/// <param name="Key">The normalized key, e.g. <c>title</c> or <c>pdf.producer</c>.</param>
/// <param name="Value">The value; dates of the well-known keys are ISO 8601 UTC.</param>
public sealed record MetadataPair(string Key, string Value);