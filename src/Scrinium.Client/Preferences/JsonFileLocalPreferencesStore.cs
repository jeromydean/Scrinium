using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace Scrinium.Client.Preferences;

/// <summary>
/// Keeps the desktop app's choices in a JSON file (UI-30), by default under the user's local app data folder
/// (<see cref="ScriniumClientOptions.DefaultPreferencesFilePath"/>). A save writes a temporary file in the same folder
/// and then moves it over the old one, so a crash mid-write never leaves half a file. A missing, empty or broken
/// file gives the defaults.
/// </summary>
public sealed partial class JsonFileLocalPreferencesStore : ILocalPreferencesStore
{
  private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
  {
    WriteIndented = true,
    Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
  };

  private readonly string _filePath;
  private readonly ILogger<JsonFileLocalPreferencesStore> _logger;

  /// <summary>Creates the store for one file.</summary>
  /// <param name="filePath">The file's path; its folder is created on the first save.</param>
  /// <param name="logger">Where read and write problems are logged.</param>
  /// <exception cref="ArgumentException"><paramref name="filePath"/> is blank.</exception>
  /// <exception cref="ArgumentNullException"><paramref name="logger"/> is null.</exception>
  public JsonFileLocalPreferencesStore(string filePath, ILogger<JsonFileLocalPreferencesStore> logger)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
    ArgumentNullException.ThrowIfNull(logger);
    _filePath = filePath;
    _logger = logger;
  }

  /// <inheritdoc />
  public LocalPreferences Load()
  {
    try
    {
      if (!File.Exists(_filePath))
      {
        return LocalPreferences.Default;
      }

      string json = File.ReadAllText(_filePath);
      if (string.IsNullOrWhiteSpace(json))
      {
        LogUnreadable(_logger, _filePath, "the file is empty");
        return LocalPreferences.Default;
      }

      LocalPreferences? preferences = JsonSerializer.Deserialize<LocalPreferences>(json, JsonOptions);
      if (preferences is null || !Enum.IsDefined(preferences.View))
      {
        LogUnreadable(_logger, _filePath, "the file holds no known preferences");
        return LocalPreferences.Default;
      }

      return preferences;
    }
    catch (JsonException ex)
    {
      LogUnreadable(_logger, _filePath, ex.Message);
    }
    catch (IOException ex)
    {
      LogUnreadable(_logger, _filePath, ex.Message);
    }
    catch (UnauthorizedAccessException ex)
    {
      LogUnreadable(_logger, _filePath, ex.Message);
    }

    return LocalPreferences.Default;
  }

  /// <inheritdoc />
  public async Task SaveAsync(LocalPreferences preferences, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(preferences);
    string? folder = Path.GetDirectoryName(Path.GetFullPath(_filePath));
    string temporary = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
      if (!string.IsNullOrEmpty(folder))
      {
        Directory.CreateDirectory(folder);
      }

      await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(preferences, JsonOptions), ct);
      File.Move(temporary, _filePath, overwrite: true);
    }
    catch (IOException ex)
    {
      LogNotSaved(_logger, _filePath, ex.Message);
      DeleteQuietly(temporary);
    }
    catch (UnauthorizedAccessException ex)
    {
      LogNotSaved(_logger, _filePath, ex.Message);
      DeleteQuietly(temporary);
    }
    catch (OperationCanceledException)
    {
      DeleteQuietly(temporary);
      throw;
    }
  }

  private void DeleteQuietly(string path)
  {
    try
    {
      File.Delete(path);
    }
    catch (IOException ex)
    {
      LogNotSaved(_logger, path, ex.Message);
    }
    catch (UnauthorizedAccessException ex)
    {
      LogNotSaved(_logger, path, ex.Message);
    }
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "Preferences file {Path} could not be read ({Reason}); using the defaults")]
  private static partial void LogUnreadable(ILogger logger, string path, string reason);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Preferences could not be saved to {Path} ({Reason})")]
  private static partial void LogNotSaved(ILogger logger, string path, string reason);
}