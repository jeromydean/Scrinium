using System.Globalization;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>One row of the Settings → Tags or Document types list (POC-5).</summary>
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

  /// <summary><c>true</c> when archived.</summary>
  public bool IsArchived => Entry.Archived;

  /// <summary>The accessible name of the row's button, e.g. "Edit Finance, 12 documents".</summary>
  public string AccessibleName => string.Concat("Edit ", Entry.Name, ", ", DocumentsText, Entry.Archived ? ", archived" : string.Empty);

  /// <summary>Returns "1 document" or "<paramref name="count"/> documents".</summary>
  public static string DocumentsCount(int count) =>
    string.Format(CultureInfo.InvariantCulture, count == 1 ? "{0} document" : "{0:N0} documents", count);
}