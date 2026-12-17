namespace Scrinium.Client;

/// <summary>Calls the Scrinium API.</summary>
public interface IScriniumApiClient
{
  /// <summary>Checks whether the API can be reached and whether it needs a signed-in user.</summary>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<ApiStatus> ProbeAsync(CancellationToken ct = default);
}