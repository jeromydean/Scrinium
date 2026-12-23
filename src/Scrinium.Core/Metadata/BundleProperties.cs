using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Metadata;

/// <summary>A bundle's properties as they are now (POC-5): what a save answers with, and a 412 carries.</summary>
/// <param name="Version">The properties version.</param>
/// <param name="Title">The stored title, or <c>null</c>.</param>
/// <param name="DocumentTypeId">The document type, or <c>null</c>.</param>
/// <param name="ChangedAt">When the title or type last changed, or <c>null</c>.</param>
/// <param name="ChangedBy">Who last changed them, or <c>null</c>.</param>
/// <param name="TagIds">The bundle's tags.</param>
public sealed record BundleProperties(long Version, string? Title, Identity? DocumentTypeId, DateTimeOffset? ChangedAt, Identity? ChangedBy, IReadOnlyList<Identity> TagIds)
{
  /// <summary>Reads the properties of <paramref name="bundle"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is null.</exception>
  public static BundleProperties Of(Models.Bundle bundle)
  {
    ArgumentNullException.ThrowIfNull(bundle);
    return new BundleProperties(bundle.PropertiesVersion, bundle.Title, bundle.DocumentTypeId, bundle.PropertiesChangedAt, bundle.PropertiesChangedBy, bundle.TagIds);
  }
}