namespace Scrinium.Core.Health;

/// <summary>One database table's size with its indexes (ADMIN-1).</summary>
/// <param name="Name">The table's name.</param>
/// <param name="Bytes">Its size on disk, indexes included.</param>
public sealed record TableSize(string Name, long Bytes);