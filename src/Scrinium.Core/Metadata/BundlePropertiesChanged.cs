using Scrinium.Core.Models;

namespace Scrinium.Core.Metadata;

/// <summary>The payload of a <c>BundlePropertiesChanged</c> event (POC-5).</summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="Version">The properties version after the change.</param>
/// <param name="Changes">The fields that changed, with old and new values.</param>
public sealed record BundlePropertiesChanged(Guid BundleId, long Version, IReadOnlyList<PropertyChange> Changes);