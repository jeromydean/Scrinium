using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Preferences;

/// <summary>
/// Keeps the desktop app's choices in a JSON file (UI-30), by default under the user's local app data folder
/// (<see cref="ScriniumClientOptions.DefaultPreferencesFilePath"/>). A save writes a temporary file in the same folder
/// and then moves it over the old one, so a crash mid-write never leaves half a file. A missing, empty or broken
/// file gives the defaults, and a wrong value gives that field's default (PREF-1).
/// </summary>
public sealed partial class JsonFileLocalPreferencesStore : ILocalPreferencesStore
{
  private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
  {
    WriteIndented = true,
    Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
  };

  private const string ViewProperty = "view";
  private const string ThemeProperty = "theme";
  private const string DefaultSortFieldProperty = "defaultSortField";
  private const string DefaultSortDescendingProperty = "defaultSortDescending";
  private const string DefaultZoomProperty = "defaultZoom";
  private const string InspectorPinnedProperty = "inspectorPinned";
  private const string PageStripPinnedProperty = "pageStripPinned";
  private const string TableColumnsProperty = "tableColumns";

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
  /// <remarks>
  /// Each known property is read on its own (PREF-1): a missing or invalid one gets its default and the others are
  /// kept. An enum must be a JSON string naming a member exactly; a bool must be JSON <c>true</c> or <c>false</c>; a column's
  /// width must be a whole number within its limits, and each is read on its own (UI-47).
  /// Unknown properties are ignored; a root that isn't an object gives all defaults.
  /// </remarks>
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

      using JsonDocument document = JsonDocument.Parse(json);
      JsonElement root = document.RootElement;
      if (root.ValueKind != JsonValueKind.Object)
      {
        LogUnreadable(_logger, _filePath, "the file holds no known preferences");
        return LocalPreferences.Default;
      }

      LocalPreferences defaults = LocalPreferences.Default;
      List<string> invalid = [];
      LocalPreferences preferences = new(
        ReadEnum(root, ViewProperty, defaults.View, invalid),
        ReadEnum(root, ThemeProperty, defaults.Theme, invalid),
        ReadEnum(root, DefaultSortFieldProperty, defaults.DefaultSortField, invalid),
        ReadBool(root, DefaultSortDescendingProperty, defaults.DefaultSortDescending, invalid),
        ReadEnum(root, DefaultZoomProperty, defaults.DefaultZoom, invalid),
        ReadBool(root, InspectorPinnedProperty, defaults.InspectorPinned, invalid),
        ReadBool(root, PageStripPinnedProperty, defaults.PageStripPinned, invalid))
      {
        TableColumns = ReadColumnWidths(root, invalid),
      };
      if (invalid.Count > 0)
      {
        LogInvalidProperties(_logger, _filePath, string.Join(", ", invalid));
      }

      return preferences.Normalized();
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

  // A string naming a member exactly (ordinal); numbers and numeric strings such as "1" are rejected.
  private static T ReadEnum<T>(JsonElement root, string name, T fallback, List<string> invalid)
    where T : struct, Enum
  {
    if (!root.TryGetProperty(name, out JsonElement value))
    {
      return fallback;
    }

    if (value.ValueKind == JsonValueKind.String
      && value.GetString() is { } text
      && Enum.GetNames<T>().Contains(text, StringComparer.Ordinal))
    {
      return Enum.Parse<T>(text, ignoreCase: false);
    }

    invalid.Add(name);
    return fallback;
  }

  // One number per column that isn't at its default width (UI-47).
  private static ResultTableColumnWidths ReadColumnWidths(JsonElement root, List<string> invalid)
  {
    ResultTableColumnWidths widths = ResultTableColumnWidths.Default;
    if (!root.TryGetProperty(TableColumnsProperty, out JsonElement columns))
    {
      return widths;
    }

    if (columns.ValueKind != JsonValueKind.Object)
    {
      invalid.Add(TableColumnsProperty);
      return widths;
    }

    foreach (ResultTableColumn column in Enum.GetValues<ResultTableColumn>().Where(c => c != ResultTableColumn.Title))
    {
      string name = JsonNamingPolicy.CamelCase.ConvertName(column.ToString());
      if (!columns.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
      {
        continue;
      }

      if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int width) && ResultTableColumnLimits.Of(column).Allows(width))
      {
        widths = widths.With(column, width);
      }
      else
      {
        invalid.Add(TableColumnsProperty + "." + name);
      }
    }

    return widths;
  }

  private static bool ReadBool(JsonElement root, string name, bool fallback, List<string> invalid)
  {
    if (!root.TryGetProperty(name, out JsonElement value))
    {
      return fallback;
    }

    switch (value.ValueKind)
    {
      case JsonValueKind.True:
        return true;
      case JsonValueKind.False:
        return false;
      default:
        invalid.Add(name);
        return fallback;
    }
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

  [LoggerMessage(Level = LogLevel.Warning, Message = "Preferences file {Path} has invalid values for {Properties}; those use their defaults")]
  private static partial void LogInvalidProperties(ILogger logger, string path, string properties);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Preferences could not be saved to {Path} ({Reason})")]
  private static partial void LogNotSaved(ILogger logger, string path, string reason);
}