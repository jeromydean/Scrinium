using System.Globalization;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>Turns check results into the printed report and the process exit code.</summary>
public static class LiveCheckReport
{
  /// <summary>Exit code when every check passed.</summary>
  public const int Passed = 0;

  /// <summary>Exit code when a check failed, nothing ran, or the stack was not ready.</summary>
  public const int Failed = 1;

  /// <summary>Exit code for bad arguments or a missing token.</summary>
  public const int UsageError = 2;

  /// <summary>One line per result (<c>PASS  name: message</c>), then a summary line.</summary>
  public static IReadOnlyList<string> Lines(IReadOnlyList<CheckResult> results)
  {
    ArgumentNullException.ThrowIfNull(results);

    List<string> lines = [.. results.Select(r => string.Format(CultureInfo.InvariantCulture, "  {0}  {1}: {2}", r.Passed ? "PASS" : "FAIL", r.Name, r.Message))];
    int failed = results.Count(r => !r.Passed);
    lines.Add(failed == 0 && results.Count > 0
      ? string.Format(CultureInfo.InvariantCulture, "UI live check passed ({0} check(s)).", results.Count)
      : string.Format(CultureInfo.InvariantCulture, "UI live check FAILED ({0} of {1} check(s)).", failed, results.Count));
    return lines;
  }

  /// <summary><see cref="Passed"/> when at least one check ran and all passed; <see cref="Failed"/> otherwise.</summary>
  public static int ExitCode(IReadOnlyList<CheckResult> results)
  {
    ArgumentNullException.ThrowIfNull(results);
    return results.Count > 0 && results.All(r => r.Passed) ? Passed : Failed;
  }
}