namespace Scrinium.Containers.Tests;

/// <summary>Polls instead of sleeping, for effects that show up later (the index's refresh interval, a reconnect).</summary>
public static class Poll
{
  private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(200);

  /// <summary>Calls <paramref name="condition"/> until it returns true or <paramref name="timeout"/> passes.</summary>
  /// <returns>True when the condition held in time.</returns>
  public static async Task<bool> UntilAsync(Func<Task<bool>> condition, TimeSpan timeout, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(condition);

    DateTime deadline = DateTime.UtcNow + timeout;
    while (true)
    {
      if (await condition())
      {
        return true;
      }

      if (DateTime.UtcNow >= deadline)
      {
        return false;
      }

      await Task.Delay(Interval, ct);
    }
  }
}