namespace Scrinium.API.Endpoints;

/// <summary>
/// A bundle's title and type as they are now (POC-5): the body of a successful <c>PATCH /api/bundles/{id}/properties</c>
/// and of its 412, so the client can tell what changed and who changed it.
/// </summary>
/// <param name="PropertiesVersion">The properties version (also the <c>ETag</c>).</param>
/// <param name="Title">The stored title, or <c>null</c>.</param>
/// <param name="DocumentType">The document type, or <c>null</c>.</param>
/// <param name="PropertiesChangedAt">When the title or type last changed, or <c>null</c>.</param>
/// <param name="PropertiesChangedBy">Who changed them: a display name, <see cref="BundlePropertiesEndpoints.YouName"/>, or <c>null</c>.</param>
public sealed record BundlePropertiesResponse(long PropertiesVersion, string? Title, BundleDocumentTypeResponse? DocumentType, DateTimeOffset? PropertiesChangedAt, string? PropertiesChangedBy);