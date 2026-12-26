using System.Globalization;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>One entry of the inspector's document type picker (POC-5): a type, or "No type".</summary>
/// <param name="Id">The type's id; <c>null</c> for "No type".</param>
/// <param name="Name">The type's name.</param>
/// <param name="Archived"><c>true</c> for an archived type (shown only when it's the document's current type).</param>
public sealed record DocumentTypeChoice(Guid? Id, string Name, bool Archived = false)
{
  /// <summary>The "No type" entry.</summary>
  public static DocumentTypeChoice None { get; } = new(null, "No type");

  /// <summary>
  /// Returns the choice Enter picks in a type picker's text box (UI-31): the first type shown, "No type" only when it is
  /// the only match, and nothing for an empty box, so Enter never clears a type by accident.
  /// </summary>
  /// <param name="shown">The choices matching <paramref name="filter"/>, in the order shown.</param>
  /// <param name="filter">The typed text.</param>
  /// <exception cref="ArgumentNullException"><paramref name="shown"/> is null.</exception>
  public static DocumentTypeChoice? FirstMatch(IReadOnlyCollection<DocumentTypeChoice> shown, string? filter)
  {
    ArgumentNullException.ThrowIfNull(shown);
    return string.IsNullOrWhiteSpace(filter) ? null : shown.FirstOrDefault(c => c.Id is not null) ?? shown.FirstOrDefault();
  }

  /// <summary>Returns the choices matching <paramref name="filter"/> (case ignored): "No type" first, then the types in their order.</summary>
  /// <param name="types">The types to choose from.</param>
  /// <param name="filter">The typed text.</param>
  /// <exception cref="ArgumentNullException"><paramref name="types"/> is null.</exception>
  public static IReadOnlyList<DocumentTypeChoice> Matching(IEnumerable<DocumentTypeSummary> types, string? filter)
  {
    ArgumentNullException.ThrowIfNull(types);
    string text = filter?.Trim() ?? string.Empty;
    return [.. types.Select(t => new DocumentTypeChoice(t.Id, t.Name)).Prepend(None).Where(c => c.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase))];
  }

  /// <summary>The text shown: the name, with " (archived)" for an archived type.</summary>
  public string Label => Archived ? string.Format(CultureInfo.InvariantCulture, "{0} (archived)", Name) : Name;
}