namespace Scrinium.Client.ViewModels;

/// <summary>A selected document a bulk change couldn't change (POC-5), for the "couldn't be changed" list.</summary>
/// <param name="Title">The document's title as its row shows it.</param>
/// <param name="Reason">Why.</param>
public sealed record BulkFailure(string Title, string Reason);