namespace Scrinium.Client.Api;

/// <summary>One sheet found by a search.</summary>
/// <param name="SheetId">The sheet's id.</param>
/// <param name="RootId">The id of the bundle's root sheet.</param>
/// <param name="SequenceNumber">The sheet's position in its bundle (0 for the root).</param>
/// <param name="DocumentNumber">The bundle's document number, or <c>null</c> when the server doesn't know it.</param>
public sealed record SearchHit(Guid SheetId, Guid RootId, int SequenceNumber, long? DocumentNumber);