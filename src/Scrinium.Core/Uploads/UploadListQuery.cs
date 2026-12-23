namespace Scrinium.Core.Uploads;

/// <summary>A page of the uploads a caller may see (API-2).</summary>
/// <param name="CallerTokens">The caller's access tokens: an upload is visible when its bundle grants one.</param>
/// <param name="CallerSubject">The caller's subject: their own uploads whose bundle is gone stay visible to them, and <see cref="UploadListFilter.Mine"/> needs it.</param>
/// <param name="Filter">Which uploads.</param>
/// <param name="After">Where the page starts; <c>null</c> for the first page.</param>
/// <param name="Limit">The most items in the page.</param>
public sealed record UploadListQuery(IReadOnlyList<string> CallerTokens, string? CallerSubject, UploadListFilter Filter, UploadCursor? After, int Limit)
{
  /// <summary>The page size when the caller gives none.</summary>
  public const int DefaultLimit = 50;

  /// <summary>The largest page size.</summary>
  public const int MaxLimit = 100;
}