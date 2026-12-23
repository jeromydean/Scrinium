using Scrinium.Core.Health;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class DeadLetterSelectionTests
{
  private static readonly DateTime At = new(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc);
  private static readonly DeadLetter TimeoutA = Letter("Timeout after 1 ms");
  private static readonly DeadLetter TimeoutB = Letter("Timeout after 2 ms");
  private static readonly DeadLetter Refused = Letter("Refused");
  private static readonly DeadLetter[] All = [TimeoutA, TimeoutB, Refused];

  [Fact]
  public void Pick_All_TakesEvery()
  {
    Assert.Equal(3, DeadLetterSelection.All.Pick(All).Count);
  }

  [Fact]
  public void Pick_Group_TakesTheSameReason()
  {
    Assert.Equal([Key(TimeoutA), Key(TimeoutB)], DeadLetterSelection.InGroup("Timeout after <n> ms").Pick(All));
  }

  [Fact]
  public void Pick_Ids_TakesOnlyNamedDeadOnes()
  {
    DeadLetterKey missing = new(Identity.FromGuid(Guid.NewGuid()), "search-indexer");

    Assert.Equal([Key(Refused)], DeadLetterSelection.Of([Key(Refused), missing]).Pick(All));
  }

  [Fact]
  public void Of_Empty_Throws()
  {
    Assert.Throws<ArgumentException>(() => DeadLetterSelection.Of([]));
  }

  [Fact]
  public void InGroup_Blank_Throws()
  {
    Assert.Throws<ArgumentException>(() => DeadLetterSelection.InGroup(" "));
  }

  private static DeadLetterKey Key(DeadLetter letter) => new(letter.MessageId, letter.Consumer);

  private static DeadLetter Letter(string error) => new(Identity.FromGuid(Guid.NewGuid()), "search-indexer", "SheetIndexed", null, null, 5, error, At);
}