namespace Scrinium.SearchBenchmark.Queries;

/// <summary>An ACL filter query and the extra request parameters it refers to (e.g. <c>$aclc</c>).</summary>
/// <param name="Filter">The <c>fq</c> value.</param>
/// <param name="Parameters">Parameters the filter dereferences; empty when it needs none.</param>
public sealed record AclFilter(string Filter, IReadOnlyList<KeyValuePair<string, string>> Parameters);