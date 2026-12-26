using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public sealed class OpenSearchBundleDocumentTests
{
  private static readonly Identity BundleId = Identity.FromGuid(Guid.NewGuid());
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

  [Fact]
  public void From_TwoFiles_HoldsTheBundlesFieldsOnceAndEveryDistinctFileValueInPageOrder()
  {
    SheetIndexEntry first = Entry(1024, "scan.png", "image/png", UploadedAt, "Alpha page");
    SheetIndexEntry second = Entry(2048, "lease.pdf", "application/pdf", UploadedAt.AddDays(1), "beta page", new MetadataEntry(FileMetadataKeys.Title, "Lease"), new MetadataEntry(FileMetadataKeys.Author, "Lee"));
    SheetIndexEntry third = Entry(3072, "lease.pdf", "application/pdf", UploadedAt.AddDays(1), "gamma page");

    Dictionary<string, object> document = OpenSearchBundleDocument.From(new BundleIndexEntry(BundleId, [first, second, third]));

    Assert.Equal((BundleId.Value + "!bundle", "bundle", BundleId.Value.ToString()), (document["id"], document["entry_kind"], document["bundle_id"]));
    Assert.Equal((first.Sheet.Id.Value.ToString(), 1024L), (document["sheet_id"], document["position"]));
    Assert.Equal(["scan.png", "lease.pdf"], Values(document, "file_name"));
    Assert.Equal(["image/png", "application/pdf"], Values(document, "content_type"));
    Assert.Equal(["2026-12-19T09:00:00.000Z", "2026-12-20T09:00:00.000Z"], Values(document, "uploaded_at"));
    Assert.Equal(["Alpha page", "beta page", "gamma page"], Values(document, "bundle_text"));
    Assert.Equal(["user_1"], Assert.IsType<string[]>(document["access_tokens"]));
    Assert.False(document.ContainsKey("page_text"));
    Assert.False(document.ContainsKey("source_index"));
  }

  [Fact]
  public void From_FirstFileWithoutTitleOrAuthor_SortsByTheFirstOnesThereAreAndTheFirstFilesType()
  {
    SheetIndexEntry first = Entry(1024, "scan.png", "image/png", UploadedAt, null);
    SheetIndexEntry second = Entry(2048, "lease.pdf", "application/pdf", UploadedAt, null, new MetadataEntry(FileMetadataKeys.Title, "Lease"), new MetadataEntry(FileMetadataKeys.Author, "Lee"));

    Dictionary<string, object> document = OpenSearchBundleDocument.From(new BundleIndexEntry(BundleId, [first, second]));

    Assert.Equal(("Lease", "Lee"), (document["sort_title"], document["sort_author"]));
    Assert.Equal(ContentTypes.ShortLabel("image/png"), document["file_type"]);
    Assert.False(document.ContainsKey("bundle_text"));
  }

  [Fact]
  public void From_NoSheets_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => OpenSearchBundleDocument.From(new BundleIndexEntry(BundleId, [])));
  }

  private static object[] Values(Dictionary<string, object> document, string field) => Assert.IsType<object[]>(document[field]);

  private static SheetIndexEntry Entry(long position, string fileName, string contentType, DateTimeOffset uploadedAt, string? text, params MetadataEntry[] metadata)
  {
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), BundleId, position, Identity.FromGuid(Guid.NewGuid()), 0, uploadedAt, TestPrincipals.Alice);
    if (text is not null)
    {
      sheet.SetPageText(text, PageTextSource.Ocr);
    }

    SourceFile file = SourceFile.CreateOriginal(sheet.SourceFileId, "blob", fileName, contentType, 1, new string('a', 64), 1);
    return new SheetIndexEntry(sheet, 7, file, metadata, ["user_1"], PageCount: 3);
  }
}