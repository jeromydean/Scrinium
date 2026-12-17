using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Worker.Tests;

public class WorkerTests
{
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);

  [Fact]
  public async Task ExecuteAsync_SchemaReady_DispatchesOutboxBatch()
  {
    Mock<ISearchSchemaInitializer> schema = new();
    Mock<IOutboxRepository> outbox = new();
    TaskCompletionSource dispatched = new(TaskCreationOptions.RunContinuationsAsynchronously);
    outbox
      .Setup(r => r.GetUnprocessedAsync(It.IsAny<int>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .Callback(() => dispatched.TrySetResult())
      .ReturnsAsync(Array.Empty<OutboxMessage>());

    using (ServiceProvider services = BuildServices(schema.Object, outbox.Object))
    using (Worker worker = CreateWorker(services))
    {
      await worker.StartAsync(CancellationToken.None);
      await dispatched.Task.WaitAsync(WaitTimeout, TestContext.Current.CancellationToken);
      await worker.StopAsync(CancellationToken.None);
    }

    schema.Verify(s => s.EnsureSchemaAsync(It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ExecuteAsync_SchemaFails_DoesNotDispatch()
  {
    Mock<ISearchSchemaInitializer> schema = new();
    Mock<IOutboxRepository> outbox = new();
    TaskCompletionSource attempted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    schema
      .Setup(s => s.EnsureSchemaAsync(It.IsAny<CancellationToken>()))
      .Callback(() => attempted.TrySetResult())
      .ThrowsAsync(new InvalidOperationException("Wrong field type."));

    using (ServiceProvider services = BuildServices(schema.Object, outbox.Object))
    using (Worker worker = CreateWorker(services))
    {
      await worker.StartAsync(CancellationToken.None);
      await attempted.Task.WaitAsync(WaitTimeout, TestContext.Current.CancellationToken);
      await worker.StopAsync(CancellationToken.None);
    }

    outbox.Verify(
      r => r.GetUnprocessedAsync(It.IsAny<int>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
      Times.Never);
  }

  private static ServiceProvider BuildServices(ISearchSchemaInitializer schema, IOutboxRepository outbox)
  {
    ServiceCollection services = new();
    services.AddSingleton<ILogger<OutboxDispatcher>>(NullLogger<OutboxDispatcher>.Instance);
    services.AddSingleton(schema);
    services.AddSingleton(outbox);
    services.AddScoped<OutboxDispatcher>();
    return services.BuildServiceProvider();
  }

  private static Worker CreateWorker(ServiceProvider services)
  {
    return new Worker(NullLogger<Worker>.Instance, services.GetRequiredService<IServiceScopeFactory>());
  }
}