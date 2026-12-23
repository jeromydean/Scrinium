namespace Scrinium.API.Endpoints;

/// <summary>One database table's size with its indexes (ADMIN-1).</summary>
/// <param name="Name">The table.</param>
/// <param name="Bytes">Its size on disk.</param>
public sealed record TableSizeResponse(string Name, long Bytes);