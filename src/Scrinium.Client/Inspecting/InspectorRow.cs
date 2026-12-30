using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Inspecting;

/// <summary>One label and value line of the inspector, e.g. "Sheets" and "12". Two rows are equal when their texts are.</summary>
/// <param name="Label">The label, e.g. "Author".</param>
/// <param name="Value">The value as shown.</param>
public sealed record InspectorRow(string Label, string Value)
{
  /// <summary><see cref="Value"/> in pieces: an author or uploader filters the search when clicked (UI-46).</summary>
  public IReadOnlyList<DetailPart> Parts { get; init; } = [new DetailPart(Value)];

  /// <summary><c>true</c> when a piece of the value can be clicked.</summary>
  public bool HasLinks => Parts.Any(p => p.Link is not null);

  /// <summary><see cref="Parts"/> when a piece can be clicked, else none: such a value is shown as selectable text.</summary>
  public IReadOnlyList<DetailPart> LinkedParts => HasLinks ? Parts : [];

  /// <summary>Creates a row from its value's pieces.</summary>
  /// <param name="label">The label.</param>
  /// <param name="parts">The value's pieces.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static InspectorRow Of(string label, IReadOnlyList<DetailPart> parts)
  {
    ArgumentNullException.ThrowIfNull(label);
    ArgumentNullException.ThrowIfNull(parts);
    return new InspectorRow(label, DetailPart.TextOf(parts)) { Parts = parts };
  }

  /// <inheritdoc />
  public bool Equals(InspectorRow? other) => other is not null && Label == other.Label && Value == other.Value;

  /// <inheritdoc />
  public override int GetHashCode() => HashCode.Combine(Label, Value);
}