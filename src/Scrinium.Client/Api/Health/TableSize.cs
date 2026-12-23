namespace Scrinium.Client.Api.Health;

/// <summary>One database table's size (ADMIN-1).</summary>
/// <param name="Name">The table.</param>
/// <param name="Bytes">Its size on disk.</param>
public sealed record TableSize(string Name, long Bytes);