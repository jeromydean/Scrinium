using Scrinium.Core.Models;

namespace Scrinium.Core.Metadata;

/// <summary>Validates a tag's name, colour and description (POC-5). Pure; each method returns a message for a 400.</summary>
public static class TagRules
{
  /// <summary>The longest tag name.</summary>
  public const int MaxNameLength = 50;

  /// <summary>The longest description.</summary>
  public const int MaxDescriptionLength = 200;

  /// <summary>The message for a colour outside the palette.</summary>
  public static readonly string BadColorMessage = "The colour must be one of " + string.Join(", ", Enum.GetValues<TagColor>().Select(ColorName)) + ".";

  /// <summary>Checks a tag name.</summary>
  public static string? ValidateName(string? name) => ListText.ValidateName(name, MaxNameLength);

  /// <summary>Checks a description.</summary>
  public static string? ValidateDescription(string? description) => ListText.ValidateDescription(description, MaxDescriptionLength);

  /// <summary>Reads a palette colour by name (case ignored); numbers and lists of names aren't accepted.</summary>
  public static bool TryParseColor(string? value, out TagColor color)
  {
    color = default;
    string? name = ListText.Normalize(value);
    return name is not null && name.All(char.IsAsciiLetter) && Enum.TryParse(name, ignoreCase: true, out color);
  }

  /// <summary>Returns the kind's name as sent (POC-5b): <c>tag</c> or <c>access</c>.</summary>
  public static string KindName(TagKind kind) => kind == TagKind.Access ? "access" : "tag";

  /// <summary>Returns the colour's name as stored and sent: lower case.</summary>
  public static string ColorName(TagColor color) => color.ToString().ToLowerInvariant();
}