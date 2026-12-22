using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class SheetTests
{
  private static readonly Identity BundleId = Identity.FromGuid(Guid.NewGuid());
  private static readonly Identity SourceFileId = Identity.FromGuid(Guid.NewGuid());
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 30, 0, TimeSpan.Zero);
  private const string Uploader = "alice";

  [Fact]
  public void Create_ValidInputs_SetsEveryField()
  {
    Identity id = Identity.FromGuid(Guid.NewGuid());

    Sheet sheet = Sheet.Create(id, BundleId, 2048, SourceFileId, 3, UploadedAt, Uploader);

    Assert.Equal(id, sheet.Id);
    Assert.Equal(BundleId, sheet.BundleId);
    Assert.Equal(2048, sheet.Position);
    Assert.Equal(SourceFileId, sheet.SourceFileId);
    Assert.Equal(3, sheet.SourceIndex);
    Assert.Equal(UploadedAt, sheet.UploadedAt);
    Assert.Equal(Uploader, sheet.UploadedBy);
    Assert.Null(sheet.PageText);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public void Create_PositionBelowOne_ThrowsArgumentOutOfRangeException(long position)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), BundleId, position, SourceFileId, 0, UploadedAt, Uploader));
  }

  [Fact]
  public void Create_NegativeSourceIndex_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), BundleId, 1, SourceFileId, -1, UploadedAt, Uploader));
  }

  [Fact]
  public void Create_NullBundleId_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), null!, 1, SourceFileId, 0, UploadedAt, Uploader));
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  [InlineData(null)]
  public void Create_BlankUploadedBy_ThrowsArgumentException(string? uploadedBy)
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentException>(() => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), BundleId, 1, SourceFileId, 0, UploadedAt, uploadedBy!));
  }

  [Fact]
  public void Create_UploadedByAtMaxLength_IsAccepted()
  {
    string uploadedBy = new('a', Sheet.MaxUploadedByLength);

    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), BundleId, 1, SourceFileId, 0, UploadedAt, uploadedBy);

    Assert.Equal(uploadedBy, sheet.UploadedBy);
  }

  [Fact]
  public void Create_UploadedByOverMaxLength_ThrowsArgumentException()
  {
    string uploadedBy = new('a', Sheet.MaxUploadedByLength + 1);

    Assert.Throws<ArgumentException>(() => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), BundleId, 1, SourceFileId, 0, UploadedAt, uploadedBy));
  }

  [Fact]
  public void MoveTo_OtherBundle_SetsBundleAndPositionAndKeepsUploadFacts()
  {
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), BundleId, 1024, SourceFileId, 0, UploadedAt, Uploader);
    Identity otherBundle = Identity.FromGuid(Guid.NewGuid());

    sheet.MoveTo(otherBundle, 4096);

    Assert.Equal(otherBundle, sheet.BundleId);
    Assert.Equal(4096, sheet.Position);
    Assert.Equal(UploadedAt, sheet.UploadedAt);
    Assert.Equal(Uploader, sheet.UploadedBy);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-5)]
  public void MoveTo_PositionBelowOne_ThrowsArgumentOutOfRangeException(long position)
  {
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), BundleId, 1024, SourceFileId, 0, UploadedAt, Uploader);

    Assert.Throws<ArgumentOutOfRangeException>(() => sheet.MoveTo(BundleId, position));
    Assert.Equal(1024, sheet.Position);
  }

  [Fact]
  public void MoveTo_NullBundle_ThrowsArgumentNullException()
  {
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), BundleId, 1024, SourceFileId, 0, UploadedAt, Uploader);

    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => sheet.MoveTo(null!, 2048));
  }

  [Fact]
  public void SetPageText_Null_MeansNotExtracted()
  {
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), BundleId, 1, SourceFileId, 0, UploadedAt, Uploader);
    sheet.SetPageText("text", PageTextSource.Ocr);

    sheet.SetPageText(null, null);

    Assert.Null(sheet.PageText);
    Assert.Null(sheet.PageTextSource);
  }

  [Fact]
  public void SetPageText_TextAndSource_SetsBoth()
  {
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), BundleId, 1, SourceFileId, 0, UploadedAt, Uploader);

    sheet.SetPageText("scanned words", PageTextSource.Ocr);

    Assert.Equal(("scanned words", (PageTextSource?)PageTextSource.Ocr), (sheet.PageText, sheet.PageTextSource));
  }

  [Theory]
  [InlineData("text", false)]
  [InlineData(null, true)]
  public void SetPageText_OnlyOneOfTextAndSource_ThrowsArgumentException(string? text, bool hasSource)
  {
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), BundleId, 1, SourceFileId, 0, UploadedAt, Uploader);

    Assert.Throws<ArgumentException>(() => sheet.SetPageText(text, hasSource ? PageTextSource.TextLayer : null));
  }
}