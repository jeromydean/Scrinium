namespace Scrinium.Core.Health;

/// <summary>Which dead outbox deliveries an admin retries (ADMIN-1): named ones, one group, or all.</summary>
public sealed record DeadLetterSelection
{
  /// <summary><see cref="ChosenBy"/> for named deliveries.</summary>
  public const string ByIds = "ids";

  /// <summary><see cref="ChosenBy"/> for one group.</summary>
  public const string ByGroup = "group";

  /// <summary><see cref="ChosenBy"/> for all.</summary>
  public const string ByAll = "all";

  private DeadLetterSelection(string chosenBy, IReadOnlyList<DeadLetterKey> deliveries, string? group)
  {
    ChosenBy = chosenBy;
    Deliveries = deliveries;
    Group = group;
  }

  /// <summary><see cref="ByIds"/>, <see cref="ByGroup"/> or <see cref="ByAll"/>.</summary>
  public string ChosenBy { get; }

  /// <summary>The named deliveries; empty unless chosen by ids.</summary>
  public IReadOnlyList<DeadLetterKey> Deliveries { get; }

  /// <summary>The group's key (<see cref="ErrorGroups.KeyOf"/>); <c>null</c> unless chosen by group.</summary>
  public string? Group { get; }

  /// <summary>Every dead delivery.</summary>
  public static DeadLetterSelection All { get; } = new(ByAll, [], null);

  /// <summary>The named deliveries.</summary>
  /// <exception cref="ArgumentException"><paramref name="deliveries"/> is empty.</exception>
  public static DeadLetterSelection Of(IReadOnlyList<DeadLetterKey> deliveries)
  {
    ArgumentNullException.ThrowIfNull(deliveries);
    if (deliveries.Count == 0)
    {
      throw new ArgumentException("Name at least one delivery.", nameof(deliveries));
    }

    return new(ByIds, deliveries, null);
  }

  /// <summary>The dead deliveries whose error has the key <paramref name="group"/>.</summary>
  /// <exception cref="ArgumentException"><paramref name="group"/> is blank.</exception>
  public static DeadLetterSelection InGroup(string group)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(group);
    return new(ByGroup, [], group);
  }

  /// <summary>The deliveries among <paramref name="deadLetters"/> this selection takes.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="deadLetters"/> is null.</exception>
  public IReadOnlyList<DeadLetterKey> Pick(IEnumerable<DeadLetter> deadLetters)
  {
    ArgumentNullException.ThrowIfNull(deadLetters);
    IEnumerable<DeadLetter> picked = ChosenBy switch
    {
      ByAll => deadLetters,
      ByGroup => deadLetters.Where(d => string.Equals(ErrorGroups.KeyOf(d.Error), Group, StringComparison.Ordinal)),
      _ => deadLetters.Where(d => Deliveries.Contains(new DeadLetterKey(d.MessageId, d.Consumer))),
    };
    return picked.Select(d => new DeadLetterKey(d.MessageId, d.Consumer)).ToList();
  }
}