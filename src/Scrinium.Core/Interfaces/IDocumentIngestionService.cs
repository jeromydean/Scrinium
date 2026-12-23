using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Accepts uploaded documents; a processing worker turns them into sheets later.</summary>
public interface IDocumentIngestionService
{
  /// <summary>
  /// Accepts a document: stores the file (or reuses an identical stored one), creates the bundle for a new
  /// upload, and queues an ingestion job. With no <paramref name="bundleId"/>, its pages become the sheets
  /// of a new bundle; otherwise they are appended to the end of that bundle. The sheets appear once the job
  /// is done.
  /// </summary>
  /// <param name="fileStream">The file content.</param>
  /// <param name="fileName">The original file name.</param>
  /// <param name="contentType">The validated MIME type of the file.</param>
  /// <param name="bundleId">An existing bundle to append to, or <c>null</c> to start a new bundle.</param>
  /// <param name="uploader">Who uploads, recorded on every new sheet, and the ACL of a new bundle.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <returns>The job, the bundle and its document number.</returns>
  /// <remarks>A new bundle gets the next document number; appending to a bundle keeps its number.</remarks>
  /// <exception cref="ArgumentException">A new bundle would get no ACL entry, or the file is too large.</exception>
  /// <exception cref="KeyNotFoundException"><paramref name="bundleId"/> does not exist, or the caller has no entry on it.</exception>
  /// <exception cref="UnauthorizedAccessException">The caller can see <paramref name="bundleId"/> but has no Write on it.</exception>
  Task<IngestionAccepted> IngestDocumentAsync(Stream fileStream, string fileName, string contentType, Identity? bundleId, Uploader uploader, CancellationToken ct = default);

  /// <summary>
  /// Accepts a document like <see cref="IngestDocumentAsync(Stream, string, string, Identity?, Uploader, CancellationToken)"/>,
  /// and sets <paramref name="properties"/> (type and tags, POC-5) on the new bundle in the transaction that creates
  /// it, with the uploader as who changed them and their events (<c>BundlePropertiesChanged</c>, <c>BundleTagged</c>).
  /// The properties are checked before the file is stored: each tag goes through
  /// <see cref="Metadata.TagChangePolicy"/> with the level the uploader gets on the new bundle.
  /// </summary>
  /// <param name="fileStream">The file content.</param>
  /// <param name="fileName">The original file name.</param>
  /// <param name="contentType">The validated MIME type of the file.</param>
  /// <param name="bundleId">An existing bundle to append to (then <paramref name="properties"/> must be empty), or <c>null</c>.</param>
  /// <param name="uploader">Who uploads.</param>
  /// <param name="properties">The type and tags for the new bundle.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <exception cref="UploadPropertiesRejectedException">
  /// Properties sent with <paramref name="bundleId"/>, an unknown or archived type or tag, or a tag the policy refuses.
  /// </exception>
  Task<IngestionAccepted> IngestDocumentAsync(Stream fileStream, string fileName, string contentType, Identity? bundleId, Uploader uploader, UploadProperties properties, CancellationToken ct = default);
}