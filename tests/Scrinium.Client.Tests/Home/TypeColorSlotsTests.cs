using Scrinium.Client.Home;

namespace Scrinium.Client.Tests.Home;

public sealed class TypeColorSlotsTests
{
  private static readonly Guid[] Types = Enumerable.Range(1, 6).Select(i => new Guid(i, 0, 0, [0, 0, 0, 0, 0, 0, 0, 0])).ToArray();

  [Fact]
  public void Assign_First_GivesTheColorsInOrder() =>
    Assert.Equal([0, 1, 2, 3], new TypeColorSlots().Assign(Types[..4]));

  [Fact]
  public void Assign_RankingChanged_KeepsTheColorsOfTypesThatStay()
  {
    TypeColorSlots slots = new();
    slots.Assign([Types[0], Types[1], Types[2], Types[3]]);

    Assert.Equal([2, 0, 1, 3], slots.Assign([Types[2], Types[0], Types[4], Types[3]]));
  }

  [Fact]
  public void Assign_TypeComesBackToATakenColor_TheOneThatStayedKeepsIt()
  {
    TypeColorSlots slots = new();
    slots.Assign([Types[0], Types[1]]);
    slots.Assign([Types[2], Types[1]]);

    IReadOnlyList<int> colors = slots.Assign([Types[0], Types[2], Types[1]]);

    Assert.Equal([2, 0, 1], colors);
  }

  [Fact]
  public void Clear_ThenAssign_StartsOver()
  {
    TypeColorSlots slots = new();
    slots.Assign([Types[0], Types[1]]);

    slots.Clear();

    Assert.Equal([0, 1], slots.Assign([Types[1], Types[0]]));
  }

  [Fact]
  public void Assign_MoreTypesThanColors_Throws() =>
    Assert.Throws<ArgumentOutOfRangeException>(() => new TypeColorSlots().Assign(Types[..5]));
}