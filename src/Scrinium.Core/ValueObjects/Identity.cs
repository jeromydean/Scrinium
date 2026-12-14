using System;

namespace Scrinium.Core.ValueObjects;

public record Identity(Guid Value)
{
  public static Identity New() => new(Guid.NewGuid());
  public static Identity FromGuid(Guid guid) => new(guid);

  public override string ToString() => Value.ToString();
}
