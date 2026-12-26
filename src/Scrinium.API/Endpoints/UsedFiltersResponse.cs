namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>GET /api/search/used-filters</c> (WORK-1): which values any document the caller can see has.</summary>
/// <param name="Status">A document has a status.</param>
/// <param name="AssignedTo">A document is assigned.</param>
/// <param name="DocumentDate">A document has a document date.</param>
/// <param name="Due">A document has a due date.</param>
/// <param name="Expires">A document has an expiry date.</param>
public sealed record UsedFiltersResponse(bool Status, bool AssignedTo, bool DocumentDate, bool Due, bool Expires);