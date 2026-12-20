namespace Scrinium.Containers.Tests;

/// <summary>Reads each service's <c>image:</c> from a docker-compose file, without a YAML library.</summary>
public static class ComposeImages
{
  private const string ServicesKey = "services:";
  private const string ImageKey = "image:";

  /// <summary>
  /// Returns the image of every service under <c>services:</c> that has one, keyed by service name.
  /// Expects the usual layout: service names indented once, their keys one level deeper.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="yaml"/> is null.</exception>
  public static IReadOnlyDictionary<string, string> Parse(string yaml)
  {
    ArgumentNullException.ThrowIfNull(yaml);

    Dictionary<string, string> images = new(StringComparer.Ordinal);
    bool inServices = false;
    int serviceIndent = -1;
    int keyIndent = -1;
    string? service = null;

    foreach (string rawLine in yaml.Split('\n'))
    {
      string line = rawLine.TrimEnd('\r');
      string trimmed = line.TrimStart();
      if (trimmed.Length == 0 || trimmed.StartsWith('#'))
      {
        continue;
      }

      int indent = line.Length - trimmed.Length;
      if (indent == 0)
      {
        inServices = trimmed == ServicesKey;
        serviceIndent = -1;
        keyIndent = -1;
        service = null;
        continue;
      }

      if (!inServices)
      {
        continue;
      }

      if (serviceIndent < 0 || indent == serviceIndent)
      {
        if (trimmed.EndsWith(':'))
        {
          serviceIndent = indent;
          keyIndent = -1;
          service = trimmed[..^1];
        }

        continue;
      }

      // Only the service's own keys; an "image:" nested deeper belongs to something else.
      if (keyIndent < 0)
      {
        keyIndent = indent;
      }

      if (service is not null && indent == keyIndent && trimmed.StartsWith(ImageKey, StringComparison.Ordinal))
      {
        images[service] = trimmed[ImageKey.Length..].Trim().Trim('"', '\'');
      }
    }

    return images;
  }
}