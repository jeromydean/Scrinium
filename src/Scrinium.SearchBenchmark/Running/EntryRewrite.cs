namespace Scrinium.SearchBenchmark.Running;

/// <summary>What writing one bundle's entry again costs, beside writing one of its sheets.</summary>
/// <param name="Sheets">The bundle's number of sheets.</param>
/// <param name="EntryBytes">The size of the request that writes the entry.</param>
/// <param name="Entry">OpenSearch's own times for writing the entry, without a refresh.</param>
/// <param name="Sheet">OpenSearch's own times for writing one sheet, without a refresh.</param>
/// <param name="EntryRoundTrip">The round trips of writing the entry.</param>
public sealed record EntryRewrite(int Sheets, long EntryBytes, LatencySummary Entry, LatencySummary Sheet, LatencySummary EntryRoundTrip);