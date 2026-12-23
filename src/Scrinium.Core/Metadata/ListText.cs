using System.Globalization;

namespace Scrinium.Core.Metadata;

/// <summary>The text rules shared by list names, descriptions and document titles (POC-5): trimmed, no control characters.</summary>
public static class ListText
{
  /// <summary>Returns <paramref name="value"/> trimmed, or <c>null</c> when it is null or blank.</summary>
  public static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

  /// <summary>Returns the key names are compared by: trimmed and upper-cased in the invariant culture.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
  public static string KeyOf(string name)
  {
    ArgumentNullException.ThrowIfNull(name);
    return name.Trim().ToUpperInvariant();
  }

  /// <summary>Checks a required name: not blank once trimmed, at most <paramref name="maxLength"/> characters, no control characters.</summary>
  /// <returns>An error message for a 400, or <c>null</c> when the name is valid.</returns>
  public static string? ValidateName(string? name, int maxLength) => ValidateText(name, maxLength, required: true, "name");

  /// <summary>Checks an optional description: blank means none; otherwise as for a name.</summary>
  /// <returns>An error message for a 400, or <c>null</c> when the description is valid.</returns>
  public static string? ValidateDescription(string? description, int maxLength) => ValidateText(description, maxLength, required: false, "description");

  /// <summary>Checks a text field called <paramref name="field"/> in messages.</summary>
  /// <returns>An error message for a 400, or <c>null</c> when the text is valid.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="field"/> is null.</exception>
  public static string? ValidateText(string? value, int maxLength, bool required, string field)
  {
    ArgumentNullException.ThrowIfNull(field);
    string? text = Normalize(value);
    if (text is null)
    {
      return required ? string.Format(CultureInfo.InvariantCulture, "The {0} can't be empty.", field) : null;
    }

    if (text.Length > maxLength)
    {
      return string.Format(CultureInfo.InvariantCulture, "The {0} can be at most {1} characters.", field, maxLength);
    }

    return text.Any(char.IsControl)
      ? string.Format(CultureInfo.InvariantCulture, "The {0} can't contain control characters such as line breaks or tabs.", field)
      : null;
  }
}