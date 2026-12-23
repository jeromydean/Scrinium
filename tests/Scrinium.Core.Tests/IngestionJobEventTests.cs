using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class IngestionJobEventTests
{
  private static readonly Identity JobId = Identity.FromGuid(Guid.NewGuid());
  private static readonly DateTime At = new(2026, 12, 22, 14, 6, 2, DateTimeKind.Utc);

  [Fact]
  public void Create_Values_KeepsThem()
  {
    IngestionJobEvent jobEvent = IngestionJobEvent.Create(JobId, At, IngestionJobEventKind.StageFinished, IngestionStage.Split, " 38 pages ");

    Assert.Equal((JobId, At, IngestionJobEventKind.StageFinished, (IngestionStage?)IngestionStage.Split, "38 pages"), (jobEvent.JobId, jobEvent.At, jobEvent.Kind, jobEvent.Stage, jobEvent.Detail));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  public void Create_BlankDetail_StoresNull(string? detail)
  {
    Assert.Null(IngestionJobEvent.Create(JobId, At, IngestionJobEventKind.Received, null, detail).Detail);
  }

  [Fact]
  public void Create_LongDetail_IsCut()
  {
    IngestionJobEvent jobEvent = IngestionJobEvent.Create(JobId, At, IngestionJobEventKind.Failed, IngestionStage.Ocr, new string('x', IngestionJobEvent.MaxDetailLength + 5));

    Assert.Equal(IngestionJobEvent.MaxDetailLength, jobEvent.Detail?.Length);
  }

  [Fact]
  public void Create_LocalTime_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => IngestionJobEvent.Create(JobId, DateTime.SpecifyKind(At, DateTimeKind.Local), IngestionJobEventKind.Received, null, null));
  }

  [Fact]
  public void Create_NullJobId_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => IngestionJobEvent.Create(null!, At, IngestionJobEventKind.Received, null, null));
  }
}