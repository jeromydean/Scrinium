namespace Scrinium.SearchBenchmark.Data;

/// <summary>A container (cabinet or library, D7) and the tokens its ACL grants.</summary>
/// <param name="Index">The container's number, from 0.</param>
/// <param name="Id">The container's id, as indexed.</param>
/// <param name="Tokens">The principal tokens the ACL grants.</param>
public sealed record BenchContainer(int Index, string Id, IReadOnlyList<string> Tokens);