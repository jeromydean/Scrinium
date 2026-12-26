namespace Scrinium.Core.Ingestion;

/// <summary>The check digit of EAN, UPC and ITF-14 codes: from the right, the digits before it weigh 3, 1, 3, ….</summary>
public static class Gs1CheckDigit
{
  /// <summary><c>true</c> when <paramref name="digits"/> are ASCII digits and the last one is the check digit of the others.</summary>
  public static bool IsValid(string? digits) =>
    digits is { Length: > 1 } && digits.All(char.IsAsciiDigit) && digits[^1] == For(digits[..^1]);

  /// <summary>The check digit to put after <paramref name="digits"/>.</summary>
  /// <exception cref="ArgumentException"><paramref name="digits"/> is empty or has something other than ASCII digits.</exception>
  public static char For(string digits)
  {
    ArgumentException.ThrowIfNullOrEmpty(digits);
    if (!digits.All(char.IsAsciiDigit))
    {
      throw new ArgumentException("A check digit is made from digits only.", nameof(digits));
    }

    int sum = 0;
    for (int i = 0; i < digits.Length; i++)
    {
      int weight = (digits.Length - i) % 2 == 1 ? 3 : 1;
      sum += (digits[i] - '0') * weight;
    }

    return (char)('0' + ((10 - (sum % 10)) % 10));
  }
}