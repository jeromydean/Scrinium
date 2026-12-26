using CommunityToolkit.Mvvm.ComponentModel;

namespace Scrinium.Client.ViewModels;

/// <summary>One Author check box of the filters (UI-46): an exact name from the files' metadata.</summary>
public sealed partial class AuthorFilterOption : CountedFilterOption
{
  /// <summary>Creates an option, not selected, without a count.</summary>
  /// <param name="name">The exact name.</param>
  /// <exception cref="ArgumentException"><paramref name="name"/> is blank.</exception>
  public AuthorFilterOption(string name)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    Name = name;
  }

  /// <summary>The exact name, sent in <c>authorName</c>.</summary>
  public string Name { get; }

  /// <inheritdoc />
  public override string Label => Name;

  /// <summary><c>true</c> when the option is ticked.</summary>
  [ObservableProperty]
  public partial bool IsSelected { get; set; }
}