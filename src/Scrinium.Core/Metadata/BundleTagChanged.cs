namespace Scrinium.Core.Metadata;

/// <summary>The payload of a <c>BundleTagged</c> or <c>BundleUntagged</c> event (POC-5).</summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="TagId">The tag added or removed.</param>
public sealed record BundleTagChanged(Guid BundleId, Guid TagId);