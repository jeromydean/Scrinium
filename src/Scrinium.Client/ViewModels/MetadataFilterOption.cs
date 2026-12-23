using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>One document type check box or tag toggle chip of the filter panel (POC-5).</summary>
public sealed partial class MetadataFilterOption : ObservableObject
{
  /// <summary>Creates an option, not selected.</summary>
  /// <param name="id">The type's or tag's id; <c>null</c> for "No type".</param>
  /// <param name="name">The name shown.</param>
  /// <param name="isArchived"><c>true</c> when the entry is archived.</param>
  /// <param name="swatch">The tag's colours; <c>null</c> for a document type.</param>
  /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
  public MetadataFilterOption(Guid? id, string name, bool isArchived, TagSwatch? swatch = null)
  {
    ArgumentNullException.ThrowIfNull(name);
    Id = id;
    Name = name;
    IsArchived = isArchived;
    Swatch = swatch;
  }

  /// <summary>The type's or tag's id; <c>null</c> for "No type".</summary>
  public Guid? Id { get; }

  /// <summary>The entry's name.</summary>
  public string Name { get; }

  /// <summary><c>true</c> when the entry is archived.</summary>
  public bool IsArchived { get; }

  /// <summary>The tag's colours; <c>null</c> for a document type.</summary>
  public TagSwatch? Swatch { get; }

  /// <summary>The text shown: the name, with " (archived)" for an archived entry.</summary>
  public string Label => IsArchived ? string.Format(CultureInfo.InvariantCulture, "{0} (archived)", Name) : Name;

  /// <summary><c>true</c> when the option is ticked.</summary>
  [ObservableProperty]
  public partial bool IsSelected { get; set; }
}