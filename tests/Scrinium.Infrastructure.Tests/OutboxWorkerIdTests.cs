using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Infrastructure.Tests;

public class OutboxWorkerIdTests
{
  [Fact]
  public void Create_MachineNameAndInstance_JoinsThemWithAHyphen()
  {
    Guid instance = new("0f8fad5b-d9cb-469f-a165-70867728950e");

    OutboxWorkerId id = OutboxWorkerId.Create("worker-host", instance);

    Assert.Equal("worker-host-0f8fad5bd9cb469fa16570867728950e", id.Value);
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public void Create_BlankMachineName_ThrowsArgumentException(string machineName)
  {
    Assert.Throws<ArgumentException>(() => OutboxWorkerId.Create(machineName, Guid.Empty));
  }
}