namespace Scrinium.API.Endpoints;

/// <summary>One search hit as the API returns it, with plain GUID ids.</summary>
/// <param name="SheetId">The matching sheet.</param>
/// <param name="RootId">The root sheet (bundle) the sheet belongs to; equals <paramref name="SheetId"/> for a root.</param>
/// <param name="SequenceNumber">The sheet's position in its bundle (0 for a root).</param>
/// <param name="DocumentNumber">The bundle's document number, or <c>null</c> when it is unknown.</param>
public sealed record SearchHitResponse(Guid SheetId, Guid RootId, int SequenceNumber, long? DocumentNumber);