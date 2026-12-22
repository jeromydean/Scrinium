using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Running;

/// <summary>What one ACL change costs in the engine under one variant.</summary>
/// <param name="Change">What changed, e.g. "Container ACL".</param>
/// <param name="Target">Which one, e.g. "median container (5,123 bundles)".</param>
/// <param name="Variant">The ACL variant.</param>
/// <param name="Documents">Documents re-indexed.</param>
/// <param name="Seconds">Time to send them and commit; 0 when nothing is re-indexed.</param>
public sealed record AclChangeResult(string Change, string Target, AclVariant Variant, long Documents, double Seconds);