using System.Security.Cryptography;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Storage.SeaweedFS;

namespace Scrinium.Containers.Tests;

// SeaweedFSStorageService against a real filer. Every test uses its own keys.
public sealed class SeaweedFsStorageTests
{
  private const string PngType = "image/png";
  private const string OctetType = "application/octet-stream";

  private readonly SeaweedFsFixture _seaweedFs;

  public SeaweedFsStorageTests(SeaweedFsFixture seaweedFs)
  {
    _seaweedFs = seaweedFs;
  }

  [ContainerFact]
  public async Task UploadBlobAsync_ThenOpenBlobAsync_ReturnsTheSameBytesAndContentType()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] bytes = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4];
    using (HttpClient client = await ClientAsync(ct))
    using (MemoryStream upload = new(bytes))
    {
      SeaweedFSStorageService storage = new(client);

      string key = await storage.UploadBlobAsync(upload, PngType, ct);
      StoredBlob? blob = await storage.OpenBlobAsync(key, ct);

      Assert.NotNull(blob);
      await using (blob.Content)
      {
        Assert.Equal(bytes, await ReadAllAsync(blob.Content, ct));
      }

      Assert.Equal(PngType, blob.ContentType);
      Assert.Equal(bytes.Length, blob.Length);
    }
  }

  [ContainerFact]
  public async Task DeleteBlobAsync_BlobPutUnderAKey_ExistsUntilDeletedThenIsGone()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    string key = NewKey();
    using (HttpClient client = await ClientAsync(ct))
    using (MemoryStream upload = new([1, 2, 3]))
    {
      SeaweedFSStorageService storage = new(client);
      await storage.PutBlobAsync(key, upload, OctetType, ct);
      Assert.True(await storage.BlobExistsAsync(key, ct));

      await storage.DeleteBlobAsync(key, ct);

      Assert.False(await storage.BlobExistsAsync(key, ct));
      Assert.Null(await storage.OpenBlobAsync(key, ct));
    }
  }

  [ContainerFact]
  public async Task PutBlobAsync_FiveMegabytes_RoundTripsIntact()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] bytes = new byte[5 * 1024 * 1024];
    new Random(42).NextBytes(bytes);
    string key = NewKey();
    using (HttpClient client = await ClientAsync(ct))
    using (MemoryStream upload = new(bytes))
    {
      SeaweedFSStorageService storage = new(client);

      await storage.PutBlobAsync(key, upload, OctetType, ct);
      StoredBlob? blob = await storage.OpenBlobAsync(key, ct);

      Assert.NotNull(blob);
      await using (blob.Content)
      {
        Assert.Equal(SHA256.HashData(bytes), await SHA256.HashDataAsync(blob.Content, ct));
      }
    }
  }

  [ContainerFact]
  public async Task PutBlobAsync_OcrWords_RoundTripThroughTheStore()
  {
    // VIEW-2: a page's OCR word boxes are kept as a gzipped blob under their own key.
    CancellationToken ct = TestContext.Current.CancellationToken;
    OcrPage page = new(2550, 3300, [new OcrLine(new OcrBox(300, 400, 900, 440), 0.001, -7, 38, 0, [new OcrWord("Größe", new OcrBox(300, 400, 520, 433), 96), new OcrWord("42", new OcrBox(540, 400, 900, 433), 61)])]);
    string key = OcrWordsKeys.For(new Identity(Guid.NewGuid()), 3);
    using (HttpClient client = await ClientAsync(ct))
    using (MemoryStream upload = new(OcrWordsJson.Serialize(page)))
    {
      SeaweedFSStorageService storage = new(client);

      await storage.PutBlobAsync(key, upload, OcrWordsJson.ContentType, ct);
      StoredBlob? blob = await storage.OpenBlobAsync(key, ct);

      Assert.NotNull(blob);
      await using (blob.Content)
      {
        OcrPage read = OcrWordsJson.Deserialize(await ReadAllAsync(blob.Content, ct));
        Assert.Equal((page.Width, page.Height, page.Text), (read.Width, read.Height, read.Text));
        Assert.Equal(page.Lines[0].Words, read.Lines[0].Words);
      }
    }
  }

  [ContainerFact]
  public async Task OpenBlobAsync_KeyThatNeverExisted_ReturnsNull()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      SeaweedFSStorageService storage = new(client);

      Assert.Null(await storage.OpenBlobAsync(NewKey(), ct));
      Assert.False(await storage.BlobExistsAsync(NewKey(), ct));
    }
  }

  private static string NewKey() => "test-" + Guid.NewGuid().ToString("N");

  private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken ct)
  {
    using (MemoryStream copy = new())
    {
      await stream.CopyToAsync(copy, ct);
      return copy.ToArray();
    }
  }

  private async Task<HttpClient> ClientAsync(CancellationToken ct) => new() { BaseAddress = await _seaweedFs.FilerUrlAsync(ct) };
}