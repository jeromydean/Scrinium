using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>One document type check box or tag toggle chip of the filter panel (POC-5).</summary>
public sealed partial class MetadataFilterOption : CountedFilterOption
{
  /// <summary>Creates an option, not selected.</summary>
  /// <param name="id">The type's or tag's id; <c>null</c> for "No type".</param>
  /// <param name="name">The name shown.</param>
  /// <param name="isArchived"><c>true</c> when the entry is archived.</param>
  /// <param name="swatch">The tag's colours; <c>null</c> for a document type.</param>
  /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
  /// <param name="isAccess"><c>true</c> for an Access tag (POC-5b): the chip shows a shield.</param>
  /// <param name="accessTip">The shield's tooltip with the grants, or <c>null</c> for "Access tag".</param>
  public MetadataFilterOption(Guid? id, string name, bool isArchived, TagSwatch? swatch = null, bool isAccess = false, string? accessTip = null)
  {
    ArgumentNullException.ThrowIfNull(name);
    Id = id;
    Name = name;
    IsArchived = isArchived;
    Swatch = swatch;
    IsAccess = isAccess;
    ToolTip = isAccess ? accessTip ?? AccessTagText.ShieldName : null;
  }

  /// <summary><c>true</c> for an Access tag (POC-5b).</summary>
  public bool IsAccess { get; }

  /// <summary>An Access tag's tooltip with its grants, or <c>null</c> for other options.</summary>
  public string? ToolTip { get; }

  /// <summary>The chip's tooltip: an Access tag's grants, else its label.</summary>
  public string TipText => ToolTip ?? Label;

  /// <summary>The type's or tag's id; <c>null</c> for "No type".</summary>
  public Guid? Id { get; }

  /// <summary>The entry's name.</summary>
  public string Name { get; }

  /// <summary><c>true</c> when the entry is archived.</summary>
  public bool IsArchived { get; }

  /// <summary>The tag's colours; <c>null</c> for a document type.</summary>
  public TagSwatch? Swatch { get; }

  /// <summary>The text shown: the name, with " (archived)" for an archived entry.</summary>
  public override string Label => IsArchived ? string.Format(CultureInfo.InvariantCulture, "{0} (archived)", Name) : Name;

  /// <summary><c>true</c> when the option is ticked.</summary>
  [ObservableProperty]
  public partial bool IsSelected { get; set; }
}