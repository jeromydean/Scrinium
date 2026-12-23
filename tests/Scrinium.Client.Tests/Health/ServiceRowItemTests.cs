using Scrinium.Client.Api.Health;
using Scrinium.Client.Health;

namespace Scrinium.Client.Tests.Health;

public sealed class ServiceRowItemTests
{
  private static readonly DateTimeOffset Now = new(HealthTestData.CheckedAt);

  [Theory]
  [InlineData("live", true, false, false, "Running")]
  [InlineData("silent", false, true, false, "Not answering")]
  [InlineData("stopped", false, false, true, "Stopped")]
  public void State_Instance_ShownAsSuch(string state, bool live, bool silent, bool stopped, string text)
  {
    ServiceRowItem row = new(HealthTestData.Instance("worker", state), "1.0.0", null, Now);

    Assert.Equal((live, silent, stopped, text), (row.IsLive, row.IsSilent, row.IsStopped, row.StateText));
  }

  [Fact]
  public void HasVersionDrift_OtherVersionThanMost_Marked()
  {
    ServiceInstance odd = HealthTestData.Instance("worker", version: "0.9.0");
    string? usual = ServiceRowItem.UsualVersion([HealthTestData.Instance("api"), HealthTestData.Instance("processing"), odd]);

    ServiceRowItem row = new(odd, usual, null, Now);

    Assert.Equal(("1.0.0", true, "Another version than the rest"), (usual, row.HasVersionDrift, row.DriftText));
  }

  [Fact]
  public void HasMigrationDrift_OtherMigration_Marked()
  {
    ServiceRowItem row = new(HealthTestData.Instance("api", migration: "20261201_Old"), "1.0.0", "20261223_Health", Now);

    Assert.Equal((false, true, "Expects another database migration"), (row.HasVersionDrift, row.HasMigrationDrift, row.DriftText));
  }

  [Fact]
  public void HasDrift_StoppedInstance_NotMarked()
  {
    ServiceRowItem row = new(HealthTestData.Instance("api", "stopped", version: "0.1.0", migration: "old"), "1.0.0", "20261223_Health", Now);

    Assert.False(row.HasDrift);
  }

  [Fact]
  public void UsualVersion_NoLiveInstance_Null()
  {
    Assert.Null(ServiceRowItem.UsualVersion([HealthTestData.Instance("api", "silent")]));
  }

  [Fact]
  public void Texts_Instance_StartedAndSeenAgo()
  {
    ServiceRowItem row = new(HealthTestData.Instance("api"), "1.0.0", null, Now);

    Assert.Equal(("API", "started 2 h ago", "seen 5 s ago"), (row.ServiceName, row.StartedText, row.LastSeenText));
  }

  [Fact]
  public void CheckChip_ToolTip_DescriptionDurationAndData()
  {
    CheckChipItem chip = new(HealthTestData.Check("OpenSearch", "degraded"));

    Assert.Equal("OpenSearch answered.\r\nTook 12 ms\r\nrows: 3".ReplaceLineEndings(), chip.ToolTip);
    Assert.Equal((false, true, false), (chip.IsHealthy, chip.IsDegraded, chip.IsUnhealthy));
  }
}