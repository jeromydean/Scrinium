using System.Diagnostics.CodeAnalysis;

namespace Scrinium.Core.Ingestion;

/// <summary>
/// Turns the 13-digit number the barcode library returns for UPC codes into the digits printed below the code, which are what
/// people type: 12 for UPC-A, 8 for UPC-E.
/// </summary>
public static class UpcDigits
{
  private const int Ean13Length = 13;

  /// <summary>Returns the 12 printed digits of a UPC-A code; <c>false</c> when the number is not one (it doesn't start with 0).</summary>
  /// <param name="ean13">The 13-digit number.</param>
  /// <param name="upcA">The 12 digits.</param>
  public static bool TryGetUpcA(string? ean13, [NotNullWhen(true)] out string? upcA)
  {
    upcA = ean13 is { Length: Ean13Length } && ean13[0] == '0' && ean13.All(char.IsAsciiDigit) ? ean13[1..] : null;
    return upcA is not null;
  }

  /// <summary>
  /// Returns the 8 printed digits of a UPC-E code: the number system, the 6 digits that leave out zeros, and the check
  /// digit; <c>false</c> when the number has no such short form.
  /// </summary>
  /// <param name="ean13">The 13-digit number.</param>
  /// <param name="upcE">The 8 digits.</param>
  public static bool TryGetUpcE(string? ean13, [NotNullWhen(true)] out string? upcE)
  {
    upcE = null;
    if (!TryGetUpcA(ean13, out string? digits) || digits[0] is not ('0' or '1'))
    {
      return false;
    }

    // The last of the 6 digits says where the zeros were (GS1 General Specifications, UPC-E zero suppression).
    string maker = digits[1..6];
    string item = digits[6..11];
    string? six = (maker, item) switch
    {
      _ when maker[2] is '0' or '1' or '2' && maker[3..] == "00" && item[..2] == "00" => maker[..2] + item[2..] + maker[2],
      _ when maker[3..] == "00" && item[..3] == "000" => maker[..3] + item[3..] + "3",
      _ when maker[4] == '0' && item[..4] == "0000" => maker[..4] + item[4] + "4",
      _ when item[..4] == "0000" && item[4] >= '5' => maker + item[4],
      _ => null,
    };
    upcE = six is null ? null : digits[0] + six + digits[11];
    return upcE is not null;
  }
}