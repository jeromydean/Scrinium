namespace Scrinium.Core.Uploads;

/// <summary>A page of an upload list.</summary>
/// <param name="Items">The uploads, newest first.</param>
/// <param name="Next">Where the next page starts; <c>null</c> after the last page.</param>
public sealed record UploadListPage(IReadOnlyList<UploadListEntry> Items, UploadCursor? Next);