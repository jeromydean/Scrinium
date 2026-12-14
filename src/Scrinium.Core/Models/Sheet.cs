using System;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

public class Sheet
{
  public Identity Id { get; private set; }
  public Identity BundleId { get; private set; }
  public int SequenceNumber { get; private set; }
  public string? BlobKey { get; private set; }
  public long SizeBytes { get; private set; }

  protected Sheet() { }

  public Sheet(Identity id, Identity bundleId, int sequenceNumber, long sizeBytes)
  {
    Id = id;
    BundleId = bundleId;
    SequenceNumber = sequenceNumber;
    SizeBytes = sizeBytes;
  }

  public void SetBlobKey(string blobKey) => BlobKey = blobKey;
}
