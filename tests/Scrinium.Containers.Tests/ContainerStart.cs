namespace Scrinium.Containers.Tests;

/// <summary>Limits shared by every fixture's container start.</summary>
public static class ContainerStart
{
  /// <summary>The longest a container may take to become ready (wait strategies and the start itself).</summary>
  public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

  /// <summary>Throws when container tests are off: fixtures must never touch a container runtime then.</summary>
  /// <exception cref="InvalidOperationException">Container tests are not enabled.</exception>
  public static void EnsureEnabled()
  {
    if (!ContainerTestSettings.Enabled)
    {
      throw new InvalidOperationException(ContainerTestSettings.SkipReason);
    }
  }

  /// <summary>A token that cancels after <see cref="Timeout"/> or with <paramref name="ct"/>.</summary>
  public static CancellationTokenSource TimeoutSource(CancellationToken ct)
  {
    CancellationTokenSource source = CancellationTokenSource.CreateLinkedTokenSource(ct);
    source.CancelAfter(Timeout);
    return source;
  }
}