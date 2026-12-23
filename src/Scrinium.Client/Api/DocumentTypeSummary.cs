namespace Scrinium.Client.Api;

/// <summary>A document type from <c>GET /api/document-types</c> (POC-5).</summary>
/// <param name="Id">The type's id.</param>
/// <param name="Name">The type's name.</param>
/// <param name="Description">What the type is for, or <c>null</c>.</param>
/// <param name="Archived"><c>true</c> when archived: hidden from pickers but still on its documents.</param>
public sealed record DocumentTypeSummary(Guid Id, string Name, string? Description, bool Archived);