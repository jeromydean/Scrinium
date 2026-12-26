using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Core.Tests;

public class IngestionStagesTests
{
  [Theory]
  [InlineData(IngestionStage.Convert, IngestionStage.Split)]
  [InlineData(IngestionStage.Split, IngestionStage.Extract)]
  [InlineData(IngestionStage.Extract, IngestionStage.Barcodes)]
  [InlineData(IngestionStage.Barcodes, IngestionStage.Ocr)]
  [InlineData(IngestionStage.Ocr, IngestionStage.Attach)]
  [InlineData(IngestionStage.Attach, IngestionStage.Done)]
  public void Next_UnfinishedStage_ReturnsTheFollowingStage(IngestionStage stage, IngestionStage expected)
  {
    Assert.Equal(expected, IngestionStages.Next(stage));
  }

  [Theory]
  [InlineData(IngestionStage.Done)]
  [InlineData(IngestionStage.Failed)]
  public void Next_FinishedStage_ThrowsArgumentOutOfRangeException(IngestionStage stage)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => IngestionStages.Next(stage));
  }

  [Theory]
  [InlineData(true, ContentTypes.Pdf, IngestionStage.Split)]
  [InlineData(true, ContentTypes.Tiff, IngestionStage.Split)]
  [InlineData(true, ContentTypes.Docx, IngestionStage.Convert)]
  [InlineData(true, ContentTypes.PlainText, IngestionStage.Convert)]
  [InlineData(false, ContentTypes.Pdf, IngestionStage.Attach)]
  [InlineData(false, ContentTypes.Docx, IngestionStage.Attach)]
  public void First_OwnershipAndType_DecideTheStartingStage(bool ownsSourceFile, string contentType, IngestionStage expected)
  {
    Assert.Equal(expected, IngestionStages.First(ownsSourceFile, contentType));
  }

  [Theory]
  [InlineData(true, ContentTypes.Pdf, false, IngestionStage.Split)]
  [InlineData(true, ContentTypes.Docx, false, IngestionStage.Convert)]
  [InlineData(true, ContentTypes.Docx, true, IngestionStage.Split)]
  [InlineData(false, ContentTypes.Docx, true, IngestionStage.Attach)]
  [InlineData(false, ContentTypes.Pdf, false, IngestionStage.Attach)]
  public void Restart_OwnershipTypeAndConversion_DecideWhereAJobStartsAgain(bool ownsSourceFile, string contentType, bool hasConversion, IngestionStage expected)
  {
    Assert.Equal(expected, IngestionStages.Restart(ownsSourceFile, contentType, hasConversion));
  }

  [Fact]
  public void Restart_NullContentType_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => IngestionStages.Restart(true, null!, false));
  }

  [Fact]
  public void First_NullContentType_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => IngestionStages.First(true, null!));
  }

  [Theory]
  [InlineData(IngestionStage.Convert, false)]
  [InlineData(IngestionStage.Split, false)]
  [InlineData(IngestionStage.Ocr, false)]
  [InlineData(IngestionStage.Attach, false)]
  [InlineData(IngestionStage.Done, true)]
  [InlineData(IngestionStage.Failed, true)]
  public void IsFinished_Stage_IsTrueOnlyForDoneAndFailed(IngestionStage stage, bool expected)
  {
    Assert.Equal(expected, IngestionStages.IsFinished(stage));
  }
}