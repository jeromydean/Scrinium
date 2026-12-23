using System.Reflection;

namespace Scrinium.Client.Help;

/// <summary>The app's version as the About dialog shows it (HELP-1).</summary>
public static class AppVersion
{
  /// <summary>How many characters of a source revision are shown.</summary>
  public const int RevisionLength = 7;

  /// <summary>Returns the version of <paramref name="assembly"/>: see <see cref="Describe"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="assembly"/> is null.</exception>
  public static string Of(Assembly assembly)
  {
    ArgumentNullException.ThrowIfNull(assembly);
    return Describe(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? assembly.GetName().Version?.ToString());
  }

  /// <summary>
  /// Returns "1.0.0" from an informational version, or "1.0.0 (abc1234)" when it carries a source revision after
  /// <c>+</c> (the SDK adds the commit); "unknown" when there is none.
  /// </summary>
  public static string Describe(string? informationalVersion)
  {
    if (string.IsNullOrWhiteSpace(informationalVersion))
    {
      return "unknown";
    }

    string[] parts = informationalVersion.Trim().Split('+', 2);
    string revision = parts.Length == 2 ? parts[1].Trim() : string.Empty;
    if (revision.Length == 0)
    {
      return parts[0];
    }

    return parts[0] + " (" + (revision.Length > RevisionLength ? revision[..RevisionLength] : revision) + ")";
  }
}