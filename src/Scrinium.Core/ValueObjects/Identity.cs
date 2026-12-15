using System;
using System.Globalization;

namespace Scrinium.Core.ValueObjects;

public record Identity(Guid Value) : IParsable<Identity>
{
  public static Identity New() => new(Guid.NewGuid());
  public static Identity FromGuid(Guid guid) => new(guid);

  public override string ToString() => Value.ToString();

  public static Identity Parse(string s, IFormatProvider? provider) =>
      TryParse(s, provider, out Identity value) ? value : throw new FormatException($"Invalid Identity format: {s}");

  public static bool TryParse(string? s, IFormatProvider? provider, out Identity value)
  {
    if (Guid.TryParse(s, out Guid guid))
    {
      value = new Identity(guid);
      return true;
    }

    value = default!;
    return false;
  }
}