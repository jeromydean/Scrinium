using System.Globalization;

namespace Scrinium.Client.ViewModels;

/// <summary>One entry of the inspector's document type picker (POC-5): a type, or "No type".</summary>
/// <param name="Id">The type's id; <c>null</c> for "No type".</param>
/// <param name="Name">The type's name.</param>
/// <param name="Archived"><c>true</c> for an archived type (shown only when it's the document's current type).</param>
public sealed record DocumentTypeChoice(Guid? Id, string Name, bool Archived = false)
{
  /// <summary>The "No type" entry.</summary>
  public static DocumentTypeChoice None { get; } = new(null, "No type");

  /// <summary>The text shown: the name, with " (archived)" for an archived type.</summary>
  public string Label => Archived ? string.Format(CultureInfo.InvariantCulture, "{0} (archived)", Name) : Name;
}