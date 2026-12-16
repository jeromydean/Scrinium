using System;
using System.Collections.Generic;
using System.Linq;

using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

public class Sheet
{
  public IEnumerable<string> AllowedAccessTokens { get; private set; } = Enumerable.Empty<string>();

  public Identity Id { get; private set; } = default!;
  public Identity BundleId { get; private set; } = default!;
  public Identity? OriginalBundleId { get; private set; }

  public int SequenceNumber { get; private set; }
  public string? BlobKey { get; private set; }
  public string? PreviewBlobKey { get; private set; }
  public string? ThumbnailBlobKey { get; private set; }
  public long SizeBytes { get; private set; }

  protected Sheet() { }

  public Sheet(Identity id, Identity bundleId, int sequenceNumber, long sizeBytes, Identity? originalBundleId = null)
  {
    Id = id;
    BundleId = bundleId;
    SequenceNumber = sequenceNumber;
    SizeBytes = sizeBytes;
    OriginalBundleId = originalBundleId ?? bundleId;
  }

  public void SetAllowedAccessTokens(IEnumerable<string> tokens) => AllowedAccessTokens = tokens;

  public void SetBlobKey(string blobKey) => BlobKey = blobKey;

  public void SetPreviewBlobKey(string blobKey) => PreviewBlobKey = blobKey;

  public void SetThumbnailBlobKey(string blobKey) => ThumbnailBlobKey = blobKey;
}