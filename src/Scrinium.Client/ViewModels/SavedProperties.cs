using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>The values a document has after a save in Details (WORK-1).</summary>
/// <param name="BundleId">The document.</param>
/// <param name="Properties">Its values now.</param>
public sealed record SavedProperties(Guid BundleId, BundleProperties Properties);