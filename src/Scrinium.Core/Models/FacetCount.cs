namespace Scrinium.Core.Models;

/// <summary>One facet option and how many documents (distinct bundles) it would match (POC-6).</summary>
/// <param name="Value">
/// The option: a document type id, a content type, a tag id or an uploader's principal id; <c>null</c> for
/// "No type" in the document type facet.
/// </param>
/// <param name="Count">How many bundles match with this option, the facet's own filter left out.</param>
public sealed record FacetCount(string? Value, long Count);