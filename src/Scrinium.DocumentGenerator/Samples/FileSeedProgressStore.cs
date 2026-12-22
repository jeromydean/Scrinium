using System.Globalization;
using System.Text.Json;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// Keeps seed progress as <c>progress-&lt;seed&gt;.json</c> in a folder (by default <c>artifacts/seed</c>, which git
/// ignores). Each save writes a temporary file and moves it over the old one, so an interrupted save leaves the
/// previous progress.
/// </summary>
public sealed class FileSeedProgressStore : ISeedProgressStore
{
  private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

  private readonly string _folder;

  /// <summary>Keeps progress files in <paramref name="folder"/>.</summary>
  public FileSeedProgressStore(string folder)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(folder);
    _folder = folder;
  }

  /// <summary>The progress file of <paramref name="seed"/>.</summary>
  public string PathFor(int seed) => Path.Combine(_folder, "progress-" + seed.ToString(CultureInfo.InvariantCulture) + ".json");

  /// <inheritdoc />
  public async Task<SeedProgress?> LoadAsync(int seed, CancellationToken cancellationToken)
  {
    string path = PathFor(seed);
    if (!File.Exists(path))
    {
      return null;
    }

    await using (FileStream stream = File.OpenRead(path))
    {
      SeedProgress? progress = await JsonSerializer.DeserializeAsync<SeedProgress>(stream, Json, cancellationToken);
      return progress?.Seed == seed ? progress : null;
    }
  }

  /// <inheritdoc />
  public async Task SaveAsync(SeedProgress progress, CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(progress);
    Directory.CreateDirectory(_folder);
    string path = PathFor(progress.Seed);
    string temporary = path + ".tmp";
    await using (FileStream stream = File.Create(temporary))
    {
      await JsonSerializer.SerializeAsync(stream, progress, Json, cancellationToken);
    }

    File.Move(temporary, path, overwrite: true);
  }
}