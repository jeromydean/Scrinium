using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Core.Tests;

public class IngestionStagesTests
{
  [Theory]
  [InlineData(IngestionStage.Split, IngestionStage.Extract)]
  [InlineData(IngestionStage.Extract, IngestionStage.Attach)]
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
  [InlineData(true, IngestionStage.Split)]
  [InlineData(false, IngestionStage.Attach)]
  public void First_OwnershipOfTheFile_DecidesTheStartingStage(bool ownsSourceFile, IngestionStage expected)
  {
    Assert.Equal(expected, IngestionStages.First(ownsSourceFile));
  }

  [Theory]
  [InlineData(IngestionStage.Split, false)]
  [InlineData(IngestionStage.Attach, false)]
  [InlineData(IngestionStage.Done, true)]
  [InlineData(IngestionStage.Failed, true)]
  public void IsFinished_Stage_IsTrueOnlyForDoneAndFailed(IngestionStage stage, bool expected)
  {
    Assert.Equal(expected, IngestionStages.IsFinished(stage));
  }
}