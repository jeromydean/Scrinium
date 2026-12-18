namespace Scrinium.Client;

/// <summary>How large a downloaded rendition may be, and the sentences shown when it is missing or too large.</summary>
/// <param name="MaxBytes">The largest body accepted.</param>
/// <param name="NotAvailableMessage">Shown for a 404.</param>
/// <param name="TooLargeMessage">Shown for a body over <paramref name="MaxBytes"/>.</param>
internal sealed record RenditionLimits(long MaxBytes, string NotAvailableMessage, string TooLargeMessage);