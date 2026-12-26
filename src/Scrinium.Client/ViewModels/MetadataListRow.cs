using System.Globalization;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>One row of the Settings → Tags, Document types or Statuses list (POC-5, WORK-1).</summary>
/// <param name="Entry">The entry as the server sent it.</param>
/// <param name="Swatch">A tag's colours, or <c>null</c> for a document type.</param>
/// <param name="CreatedText">Who created it and when, e.g. "admin · 23 Dec 2026".</param>
public sealed record MetadataListRow(AdminListEntry Entry, TagSwatch? Swatch, string CreatedText)
{
  /// <summary>The entry's name.</summary>
  public string Name => Entry.Name;

  /// <summary>The description, or an empty text.</summary>
  public string DescriptionText => Entry.Description ?? string.Empty;

  /// <summary>How many documents carry it, e.g. "12 documents".</summary>
  public string DocumentsText => DocumentsCount(Entry.Documents);

  /// <summary>What uses it, e.g. "12 documents" or for a status "12 documents and 2 document types" (WORK-1).</summary>
  public string UsedByText => (Entry.Documents, Entry.DocumentTypes) switch
  {
    (_, 0) => DocumentsText,
    (0, _) => TypesCount(Entry.DocumentTypes),
    _ => DocumentsText + " and " + TypesCount(Entry.DocumentTypes),
  };

  /// <summary>A status's category in words (WORK-1); empty for the other lists.</summary>
  public string CategoryText => Entry.Category is { } category ? Api.StatusCategories.Label(category) : string.Empty;

  private static string TypesCount(int count) =>
    string.Format(CultureInfo.InvariantCulture, count == 1 ? "{0} document type" : "{0:N0} document types", count);

  /// <summary><c>true</c> when archived.</summary>
  public bool IsArchived => Entry.Archived;

  /// <summary>The accessible name of the row's button, e.g. "Edit Finance, 12 documents".</summary>
  public string AccessibleName => string.Concat("Edit ", Entry.Name, ", ", Entry.Category is null ? DocumentsText : CategoryText + ", " + UsedByText, Entry.Archived ? ", archived" : string.Empty);

  /// <summary>Returns "1 document" or "<paramref name="count"/> documents".</summary>
  public static string DocumentsCount(int count) =>
    string.Format(CultureInfo.InvariantCulture, count == 1 ? "{0} document" : "{0:N0} documents", count);
}