using System.Text;

namespace Scrinium.Containers.Tests;

/// <summary>Builds names for per-class databases and cores from code, never from input.</summary>
public static class TestNames
{
  /// <summary>PostgreSQL's identifier limit.</summary>
  public const int MaxLength = 63;

  /// <summary>
  /// Returns <c>t_&lt;class&gt;_&lt;8 hex&gt;</c>: lower-case letters, digits and underscores only, at most
  /// <see cref="MaxLength"/> characters, unique per call.
  /// </summary>
  public static string For(Type testClass)
  {
    ArgumentNullException.ThrowIfNull(testClass);

    StringBuilder slug = new();
    foreach (char c in testClass.Name)
    {
      slug.Append(char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : '_');
    }

    string suffix = "_" + Guid.NewGuid().ToString("N")[..8];
    int room = MaxLength - 2 - suffix.Length;
    string middle = slug.Length > room ? slug.ToString(0, room) : slug.ToString();
    return "t_" + middle + suffix;
  }
}