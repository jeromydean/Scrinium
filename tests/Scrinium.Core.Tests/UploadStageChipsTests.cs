using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Uploads;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class UploadStageChipsTests
{
  // One letter per chip after Received: p(ending) a(ctive) d(one) f(ailed) s(kipped).
  [Theory]
  [InlineData(IngestionStage.Split, null, true, ContentTypes.Pdf, false, "d appppp")]
  [InlineData(IngestionStage.Barcodes, null, true, ContentTypes.Pdf, false, "d ddappp")]
  [InlineData(IngestionStage.Ocr, null, true, ContentTypes.Pdf, false, "d dddapp")]
  [InlineData(IngestionStage.Convert, null, true, ContentTypes.Docx, false, "d apppppp")]
  [InlineData(IngestionStage.Extract, null, true, ContentTypes.Docx, false, "d ddapppp")]
  [InlineData(IngestionStage.Done, null, true, ContentTypes.Pdf, false, "d ddddda")]
  [InlineData(IngestionStage.Done, null, true, ContentTypes.Pdf, true, "d dddddd")]
  [InlineData(IngestionStage.Failed, IngestionStage.Split, true, ContentTypes.Pdf, false, "d fppppp")]
  [InlineData(IngestionStage.Failed, IngestionStage.Attach, true, ContentTypes.Pdf, false, "d ddddfp")]
  [InlineData(IngestionStage.Attach, null, false, ContentTypes.Pdf, false, "d ssssap")]
  [InlineData(IngestionStage.Done, null, false, ContentTypes.Docx, true, "d sssssdd")]
  [InlineData(IngestionStage.Failed, null, true, ContentTypes.Pdf, false, "d ddddfp")]
  public void For_StageAndFile_GivesEachChipsState(IngestionStage stage, IngestionStage? failedStage, bool owns, string contentType, bool indexed, string expected)
  {
    IReadOnlyList<UploadStageChip> chips = UploadStageChips.For(stage, failedStage, owns, contentType, indexed);

    Assert.Equal(expected, Letters(chips));
  }

  [Fact]
  public void For_FileThatNeedsConversion_ListsConvertAfterReceived()
  {
    IReadOnlyList<UploadStageChip> chips = UploadStageChips.For(IngestionStage.Convert, null, true, ContentTypes.Docx, false);

    Assert.Equal(["Received", "Convert", "Split", "Text", "Barcodes", "OCR", "Attach", "Indexed"], chips.Select(c => c.Name));
  }

  [Fact]
  public void For_Pdf_HasNoConvertChip()
  {
    IReadOnlyList<UploadStageChip> chips = UploadStageChips.For(IngestionStage.Split, null, true, ContentTypes.Pdf, false);

    Assert.Equal(["Received", "Split", "Text", "Barcodes", "OCR", "Attach", "Indexed"], chips.Select(c => c.Name));
  }

  [Fact]
  public void For_NewJob_ReadsItsStageAndOwnership()
  {
    IngestionJob job = IngestionJob.Create(NewId(), NewId(), NewId(), false, ContentTypes.Pdf, DateTimeOffset.UnixEpoch, TestPrincipals.Alice);

    Assert.Equal("d ssssap", Letters(UploadStageChips.For(job, ContentTypes.Pdf, indexed: false)));
  }

  [Fact]
  public void For_NullContentType_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => UploadStageChips.For(IngestionStage.Split, null, true, null!, false));
  }

  [Theory]
  [InlineData(IngestionStage.Done)]
  [InlineData(IngestionStage.Failed)]
  public void NameOf_FinishedStage_ThrowsArgumentOutOfRangeException(IngestionStage stage)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => UploadStageChips.NameOf(stage));
  }

  private static Identity NewId() => Identity.FromGuid(Guid.NewGuid());

  private static string Letters(IReadOnlyList<UploadStageChip> chips) =>
    Letter(chips[0].State) + " " + string.Concat(chips.Skip(1).Select(c => Letter(c.State)));

  private static string Letter(UploadStageState state) => state switch
  {
    UploadStageState.Pending => "p",
    UploadStageState.Active => "a",
    UploadStageState.Done => "d",
    UploadStageState.Failed => "f",
    UploadStageState.Skipped => "s",
    _ => "?",
  };
}