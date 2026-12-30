using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>One file type check box of the filter panel.</summary>
public sealed class SearchFileTypeOption : SelectableFilterOption
{
  /// <summary>Creates the check box for <paramref name="fileType"/>, not ticked.</summary>
  public SearchFileTypeOption(SearchFileType fileType)
  {
    ArgumentNullException.ThrowIfNull(fileType);
    FileType = fileType;
  }

  /// <summary>The file type.</summary>
  public SearchFileType FileType { get; }

  /// <summary>The name shown next to the check box.</summary>
  public override string Label => FileType.Label;
}