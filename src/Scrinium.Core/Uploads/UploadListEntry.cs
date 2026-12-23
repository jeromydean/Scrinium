using Scrinium.Core.Models;

namespace Scrinium.Core.Uploads;

/// <summary>An upload in a list, with the facts of its file and bundle.</summary>
/// <param name="Job">The ingestion job.</param>
/// <param name="FileName">The uploaded file's name.</param>
/// <param name="ContentType">The uploaded file's content type.</param>
/// <param name="SizeBytes">The uploaded file's size.</param>
/// <param name="PageCount">The pages found, once known (the conversion's for a converted file).</param>
/// <param name="DocumentNumber">The bundle's number, or <c>null</c> when the bundle no longer exists.</param>
/// <param name="CallerCanRead">
/// <c>true</c> when the caller holds an entry on the bundle. Without one, the API hides <paramref name="FileName"/>:
/// file names often name people, and seeing everyone's uploads (or uploading as a service) grants no content.
/// </param>
public sealed record UploadListEntry(IngestionJob Job, string FileName, string ContentType, long SizeBytes, int? PageCount, long? DocumentNumber, bool CallerCanRead = true);