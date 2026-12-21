using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class SourceFileTests
{
  private static readonly string Hash = new('a', SourceFile.ContentHashLength);

  [Fact]
  public void CreateOriginal_ValidInputs_IsNotAConversion()
  {
    Identity id = Identity.FromGuid(Guid.NewGuid());

    SourceFile file = SourceFile.CreateOriginal(id, "blob-1", "scan.tiff", ContentTypes.Tiff, 2048, Hash, 3);

    Assert.Equal(id, file.Id);
    Assert.Equal("blob-1", file.BlobKey);
    Assert.Equal("scan.tiff", file.FileName);
    Assert.Equal(ContentTypes.Tiff, file.ContentType);
    Assert.Equal(2048, file.SizeBytes);
    Assert.Equal(Hash, file.ContentHash);
    Assert.Equal(3, file.PageCount);
    Assert.Null(file.ConvertedFromId);
    Assert.False(file.IsConversion);
  }

  [Fact]
  public void CreateOriginal_WithoutPageCount_IsPendingWithNoPageCount()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "scan.pdf", ContentTypes.Pdf, 10, Hash);

    Assert.Equal(SourceFileStatus.Pending, file.Status);
    Assert.Null(file.PageCount);
  }

  [Fact]
  public void CreateOriginal_WithPageCount_IsReady()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "scan.pdf", ContentTypes.Pdf, 10, Hash, 3);

    Assert.Equal(SourceFileStatus.Ready, file.Status);
  }

  [Fact]
  public void MarkSplit_PendingFile_SetsThePageCountAndMayBeRepeated()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "scan.pdf", ContentTypes.Pdf, 10, Hash);

    file.MarkSplit(4);
    file.MarkSplit(2);

    Assert.Equal((2, SourceFileStatus.Pending), (file.PageCount, file.Status));
  }

  [Fact]
  public void MarkSplit_ZeroPages_ThrowsArgumentOutOfRangeException()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "scan.pdf", ContentTypes.Pdf, 10, Hash);

    Assert.Throws<ArgumentOutOfRangeException>(() => file.MarkSplit(0));
  }

  [Fact]
  public void MarkReady_PendingFile_MakesItReady()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "scan.pdf", ContentTypes.Pdf, 10, Hash);

    file.MarkReady();

    Assert.Equal(SourceFileStatus.Ready, file.Status);
  }

  [Fact]
  public void MarkFailed_PendingFile_MakesItFailed()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "scan.pdf", ContentTypes.Pdf, 10, Hash);

    file.MarkFailed();

    Assert.Equal(SourceFileStatus.Failed, file.Status);
  }

  [Fact]
  public void StatusChanges_FileNotPending_ThrowInvalidOperationException()
  {
    SourceFile ready = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "scan.pdf", ContentTypes.Pdf, 10, Hash, 1);

    Assert.Throws<InvalidOperationException>(ready.MarkReady);
    Assert.Throws<InvalidOperationException>(ready.MarkFailed);
    Assert.Throws<InvalidOperationException>(() => ready.MarkSplit(1));
  }

  [Fact]
  public void CreateOriginal_NoFixedPages_AllowsNullPageCount()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "report.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", 10, Hash, null);

    Assert.Null(file.PageCount);
  }

  [Fact]
  public void CreateOriginal_LongFileName_IsTruncated()
  {
    string fileName = new('a', SourceFile.MaxFileNameLength + 10);

    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", fileName, ContentTypes.Pdf, 10, Hash, 1);

    Assert.Equal(SourceFile.MaxFileNameLength, file.FileName.Length);
  }

  [Theory]
  [InlineData("")]
  [InlineData("abc")]
  [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
  [InlineData("gggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggg")]
  public void CreateOriginal_InvalidHash_ThrowsArgumentException(string hash)
  {
    Assert.Throws<ArgumentException>(() => SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "a.pdf", ContentTypes.Pdf, 10, hash, 1));
  }

  [Theory]
  [InlineData("", "a.pdf", ContentTypes.Pdf)]
  [InlineData("blob-1", " ", ContentTypes.Pdf)]
  [InlineData("blob-1", "a.pdf", "")]
  public void CreateOriginal_BlankText_ThrowsArgumentException(string blobKey, string fileName, string contentType)
  {
    Assert.Throws<ArgumentException>(() => SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), blobKey, fileName, contentType, 10, Hash, 1));
  }

  [Fact]
  public void CreateOriginal_NegativeSize_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "a.pdf", ContentTypes.Pdf, -1, Hash, 1));
  }

  [Fact]
  public void CreateOriginal_ZeroPages_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "a.pdf", ContentTypes.Pdf, 10, Hash, 0));
  }

  [Fact]
  public void CreateConversion_FromOriginal_IsPdfThatPointsAtOriginal()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "report.docx", ContentTypes.Docx, 10, Hash, null);

    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, Hash, 4);

    Assert.True(conversion.IsConversion);
    Assert.Equal(original.Id, conversion.ConvertedFromId);
    Assert.Equal(ContentTypes.Pdf, conversion.ContentType);
    Assert.Equal("report.docx", conversion.FileName);
    Assert.Equal(4, conversion.PageCount);
    Assert.Equal(SourceFileStatus.Ready, conversion.Status);
  }

  [Fact]
  public void CreateConversion_FromConversion_ThrowsArgumentException()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "report.docx", ContentTypes.Docx, 10, Hash, null);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, Hash, 4);

    Assert.Throws<ArgumentException>(() => SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), conversion, "blob-3", 20, Hash, 4));
  }

  [Fact]
  public void CreateConversion_NullOriginal_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), null!, "blob-2", 20, Hash, 4));
  }

  [Fact]
  public void CreateConversion_WithoutPageCount_IsAPendingPdfWithNoPageCountThatPointsAtTheOriginal()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "report.docx", ContentTypes.Docx, 10, Hash);
    Identity id = Identity.FromGuid(Guid.NewGuid());

    SourceFile conversion = SourceFile.CreateConversion(id, original, "blob-2", 20, Hash);

    Assert.Equal((id, "blob-2", 20L), (conversion.Id, conversion.BlobKey, conversion.SizeBytes));
    Assert.Equal((SourceFileStatus.Pending, (int?)null), (conversion.Status, conversion.PageCount));
    Assert.Equal((ContentTypes.Pdf, "report.docx"), (conversion.ContentType, conversion.FileName));
    Assert.Equal(original.Id, conversion.ConvertedFromId);
    Assert.True(conversion.IsConversion);
  }

  [Theory]
  [InlineData(ContentTypes.Pdf)]
  [InlineData(ContentTypes.Jpeg)]
  [InlineData(ContentTypes.OctetStream)]
  public void CreateConversion_OriginalThatIsNotConverted_ThrowsArgumentException(string contentType)
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "a.pdf", contentType, 10, Hash);

    Assert.Throws<ArgumentException>(() => SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, Hash));
    Assert.Throws<ArgumentException>(() => SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, Hash, 4));
  }

  [Fact]
  public void CreateConversion_PendingFromConversion_ThrowsArgumentException()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "report.docx", ContentTypes.Docx, 10, Hash);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, Hash);

    Assert.Throws<ArgumentException>(() => SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), conversion, "blob-3", 20, Hash));
  }

  [Fact]
  public void MarkSplitThenMarkReady_PendingConversion_IsReadyWithThePageCount()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "report.docx", ContentTypes.Docx, 10, Hash);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, Hash);

    conversion.MarkSplit(5);
    conversion.MarkReady();

    Assert.Equal((SourceFileStatus.Ready, (int?)5), (conversion.Status, conversion.PageCount));
  }

  [Fact]
  public void MarkFailed_PendingConversion_IsFailed()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "report.docx", ContentTypes.Docx, 10, Hash);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, Hash);

    conversion.MarkFailed();

    Assert.Equal(SourceFileStatus.Failed, conversion.Status);
  }
}