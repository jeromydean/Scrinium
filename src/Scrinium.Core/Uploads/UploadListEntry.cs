using Scrinium.Core.Models;

namespace Scrinium.Core.Uploads;

/// <summary>An upload in a list, with the facts of its file and bundle.</summary>
/// <param name="Job">The ingestion job.</param>
/// <param name="FileName">The uploaded file's name.</param>
/// <param name="ContentType">The uploaded file's content type.</param>
/// <param name="SizeBytes">The uploaded file's size.</param>
/// <param name="PageCount">The pages found, once known (the conversion's for a converted file).</param>
/// <param name="DocumentNumber">The bundle's number, or <c>null</c> when the bundle no longer exists.</param>
public sealed record UploadListEntry(IngestionJob Job, string FileName, string ContentType, long SizeBytes, int? PageCount, long? DocumentNumber);