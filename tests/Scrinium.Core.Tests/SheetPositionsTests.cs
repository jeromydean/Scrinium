using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public class SheetPositionsTests
{
  [Fact]
  public void First_IsOneStep()
  {
    Assert.Equal(SheetPositions.Step, SheetPositions.First);
  }

  [Theory]
  [InlineData(1, 1025)]
  [InlineData(1024, 2048)]
  [InlineData(5000, 6024)]
  public void After_LastPosition_AddsOneStep(long last, long expected)
  {
    Assert.Equal(expected, SheetPositions.After(last));
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public void After_BelowOne_ThrowsArgumentOutOfRangeException(long last)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => SheetPositions.After(last));
  }

  [Fact]
  public void After_NoRoomLeft_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => SheetPositions.After(long.MaxValue - SheetPositions.Step + 1));
  }

  [Fact]
  public void Next_EmptyBundle_ReturnsFirst()
  {
    Assert.Equal(SheetPositions.First, SheetPositions.Next(null));
  }

  [Fact]
  public void Next_LastPosition_ReturnsAfterIt()
  {
    Assert.Equal(3072, SheetPositions.Next(2048));
  }
}