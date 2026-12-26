using System.Text.Json;
using Scrinium.Core.Models;

namespace Scrinium.Core.Ingestion;

/// <summary>Which barcode types are read, and their names outside the code (ING-8).</summary>
public static class BarcodeTypes
{
  /// <summary>Every type that can be read.</summary>
  public static IReadOnlyList<BarcodeType> All { get; } = Enum.GetValues<BarcodeType>();

  /// <summary>The types read unless the settings name others: all but <see cref="BarcodeType.Itf"/> and <see cref="BarcodeType.MaxiCode"/>.</summary>
  public static IReadOnlyList<BarcodeType> Default { get; } = All.Where(t => t is not (BarcodeType.Itf or BarcodeType.MaxiCode)).ToList();

  /// <summary>The type's name in the API, e.g. <c>data_matrix</c>.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is unknown.</exception>
  public static string NameOf(BarcodeType type) => Enum.IsDefined(type)
    ? JsonNamingPolicy.SnakeCaseLower.ConvertName(type.ToString())
    : throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown barcode type.");

  /// <summary>Reads a type from its name in the settings, e.g. <c>DataMatrix</c>, ignoring case. A number is not a name.</summary>
  public static bool TryParse(string? name, out BarcodeType type)
  {
    foreach (BarcodeType known in All)
    {
      if (string.Equals(known.ToString(), name?.Trim(), StringComparison.OrdinalIgnoreCase))
      {
        type = known;
        return true;
      }
    }

    type = default;
    return false;
  }
}