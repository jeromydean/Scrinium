namespace Scrinium.Client.Api;

/// <summary>A new Access tag (<c>POST /api/admin/access-tags</c>, POC-5b).</summary>
/// <param name="Name">The name.</param>
/// <param name="Color">The palette colour name.</param>
/// <param name="Description">The description (empty for none).</param>
/// <param name="Grants">1 to 5 grants.</param>
/// <param name="AddedBy">Groups that may add it without Manage.</param>
/// <param name="RemovedBy">Groups that may remove it without Manage.</param>
public sealed record AccessTagCreate(string Name, string Color, string Description, IReadOnlyList<AccessTagGrantChange> Grants, IReadOnlyList<Guid> AddedBy, IReadOnlyList<Guid> RemovedBy);
