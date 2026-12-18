using Scrinium.Client.Api;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>Runs live checks one after another and records each outcome.</summary>
public static class LiveCheckRunner
{
  /// <summary>
  /// Runs <paramref name="checks"/> (or only the one named <paramref name="only"/>) with
  /// <paramref name="run"/>. A check fails when it throws <see cref="LiveCheckFailedException"/> or
  /// <see cref="ScriniumApiException"/>; the next check still runs. Other exceptions are bugs in the
  /// tool and stop the run.
  /// </summary>
  /// <param name="checks">The checks, in the order to run them.</param>
  /// <param name="only">The name of the one check to run, or <c>null</c> for all (case-insensitive).</param>
  /// <param name="run">Runs one check, including any reset before it.</param>
  /// <returns>One result per check run.</returns>
  /// <exception cref="ArgumentException">No check is named <paramref name="only"/>.</exception>
  public static async Task<IReadOnlyList<CheckResult>> RunAsync(IReadOnlyList<ILiveCheck> checks, string? only, Func<ILiveCheck, Task> run)
  {
    ArgumentNullException.ThrowIfNull(checks);
    ArgumentNullException.ThrowIfNull(run);

    List<ILiveCheck> selected = only is null
      ? [.. checks]
      : [.. checks.Where(c => string.Equals(c.Name, only, StringComparison.OrdinalIgnoreCase))];
    if (selected.Count == 0)
    {
      throw new ArgumentException(
        $"No check named '{only}'. Checks: {string.Join(", ", checks.Select(c => c.Name))}.",
        nameof(only));
    }

    List<CheckResult> results = [];
    foreach (ILiveCheck check in selected)
    {
      try
      {
        await run(check);
        results.Add(new CheckResult(check.Name, true, check.Description));
      }
      catch (LiveCheckFailedException ex)
      {
        results.Add(new CheckResult(check.Name, false, ex.Message));
      }
      catch (ScriniumApiException ex)
      {
        results.Add(new CheckResult(check.Name, false, "API call failed: " + ex.Message));
      }
    }

    return results;
  }
}