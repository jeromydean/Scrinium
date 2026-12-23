using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Worker.Handlers;

namespace Scrinium.Worker.Tests;

// POC-5b slice 4: AccessTagRuleChanged starts the re-apply when the grants changed.
public sealed class AccessTagReapplyConsumerTests
{
  private static readonly DateTimeOffset At = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
  private static readonly Guid TagId = new("7a900000-0000-4000-8000-0000000000c0");
  private static readonly AccessTagGrantValues Write = new(new Guid("9a000000-0000-4000-8000-0000000000c1"), "g_coding", "write", false, 1);
  private static readonly AccessTagGrantValues Read = Write with { Level = "read", Version = 2 };

  private readonly Mock<IAccessTagReapplyService> _reapply = new();

  [Fact]
  public async Task HandleBatchAsync_GrantsChanged_ReappliesWithTheAdminsActorAndTheEventsId()
  {
    OutboxMessage message = RuleChanged([Write], [Read]);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(message);

    Assert.Equal([DeliveryOutcome.Success(message.Id)], outcomes);
    _reapply.Verify(r => r.ReapplyAsync(Identity.FromGuid(TagId), message.Id, TestActors.Person, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task HandleBatchAsync_DelegationOnly_SucceedsWithoutReapplying()
  {
    OutboxMessage message = RuleChanged([Write], [Write]);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(message);

    Assert.Equal([DeliveryOutcome.Success(message.Id)], outcomes);
    _reapply.Verify(r => r.ReapplyAsync(It.IsAny<Identity>(), It.IsAny<Identity>(), It.IsAny<Actor>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Theory]
  [InlineData("")]
  [InlineData("not json")]
  [InlineData("{}")]
  public async Task HandleBatchAsync_InvalidPayload_FailsThatMessage(string payload)
  {
    OutboxMessage message = new(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.AccessTagRuleChanged, payload, At.UtcDateTime, TestActors.Person, At);

    DeliveryOutcome outcome = Assert.Single(await HandleAsync(message));

    Assert.Equal((false, "Invalid AccessTagRuleChanged payload."), (outcome.Succeeded, outcome.Error));
  }

  [Fact]
  public async Task HandleBatchAsync_ReapplyThrows_FailsOnlyThatMessage()
  {
    OutboxMessage failing = RuleChanged([Write], [Read]);
    OutboxMessage delegation = RuleChanged([Write], [Write]);
    _reapply.Setup(r => r.ReapplyAsync(It.IsAny<Identity>(), failing.Id, It.IsAny<Actor>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("database gone"));

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(failing, delegation);

    Assert.Equal([DeliveryOutcome.Failure(failing.Id, "database gone"), DeliveryOutcome.Success(delegation.Id)], outcomes);
  }

  [Fact]
  public void Name_IsSubscribedToAccessTagRuleChanged()
  {
    AccessTagReapplyConsumer consumer = new(_reapply.Object, NullLogger<AccessTagReapplyConsumer>.Instance);

    Assert.Equal([consumer.Name], OutboxSubscriptions.Default.ConsumersOf(OutboxMessageTypes.AccessTagRuleChanged));
  }

  private static OutboxMessage RuleChanged(IReadOnlyList<AccessTagGrantValues> before, IReadOnlyList<AccessTagGrantValues> after) =>
    new(
      Identity.FromGuid(Guid.NewGuid()),
      OutboxMessageTypes.AccessTagRuleChanged,
      OutboxPayload.For(new AccessTagRuleChange(TagId, before, after, [], [], [], [])),
      At.UtcDateTime,
      TestActors.Person,
      At);

  private Task<IReadOnlyList<DeliveryOutcome>> HandleAsync(params OutboxMessage[] messages) =>
    new AccessTagReapplyConsumer(_reapply.Object, NullLogger<AccessTagReapplyConsumer>.Instance).HandleBatchAsync(messages, TestContext.Current.CancellationToken);
}