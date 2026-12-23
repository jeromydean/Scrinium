using Scrinium.Core.Models;

namespace Scrinium.Core.Health;

/// <summary>Failed uploads with the same failed stage and reason (ADMIN-1, <see cref="ErrorGroups"/>).</summary>
/// <param name="Stage">The stage they failed at.</param>
/// <param name="Key">The reason with ids, numbers and quoted values replaced.</param>
/// <param name="Count">How many uploads.</param>
/// <param name="FirstSeen">The first failure (UTC).</param>
/// <param name="LastSeen">The last failure (UTC).</param>
public sealed record FailureGroup(IngestionStage Stage, string Key, int Count, DateTime FirstSeen, DateTime LastSeen);