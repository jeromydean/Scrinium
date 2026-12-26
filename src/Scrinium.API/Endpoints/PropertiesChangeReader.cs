using System.Globalization;
using System.Text.Json;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Reads the property fields of a <c>PATCH /api/bundles/{id}/properties</c> or <c>POST /api/bundles/properties</c> body: a field left
/// out stays as it is, one sent as <c>null</c> is cleared. Names ignore case, as the web serializer's do.
/// </summary>
public static class PropertiesChangeReader
{
  /// <summary>The title's name in a body.</summary>
  public const string Title = "title";

  /// <summary>The document type's name in a body.</summary>
  public const string DocumentTypeId = "documentTypeId";

  /// <summary>The status's name in a body.</summary>
  public const string StatusId = "statusId";

  /// <summary>The assignee's name in a body.</summary>
  public const string AssignedToId = "assignedToId";

  /// <summary>The document date's name in a body.</summary>
  public const string DocumentDate = "documentDate";

  /// <summary>The due date's name in a body.</summary>
  public const string DueDate = "dueDate";

  /// <summary>The expiry date's name in a body.</summary>
  public const string ExpiresDate = "expiresDate";

  /// <summary>Reads the fields of <paramref name="root"/>; <c>null</c> when it isn't an object or a value is malformed.</summary>
  public static BundlePropertiesChange? Read(JsonElement root)
  {
    if (root.ValueKind != JsonValueKind.Object
      || !TryText(root, Title, out bool setsTitle, out string? title)
      || !TryId(root, DocumentTypeId, out bool setsType, out Identity? typeId)
      || !TryId(root, StatusId, out bool setsStatus, out Identity? statusId)
      || !TryId(root, AssignedToId, out bool setsAssignee, out Identity? assigneeId)
      || !TryDay(root, DocumentDate, out bool setsDocumentDate, out DateOnly? documentDate)
      || !TryDay(root, DueDate, out bool setsDueDate, out DateOnly? dueDate)
      || !TryDay(root, ExpiresDate, out bool setsExpiresDate, out DateOnly? expiresDate))
    {
      return null;
    }

    return new BundlePropertiesChange(setsTitle, title, setsType, typeId)
    {
      SetsStatus = setsStatus,
      StatusId = statusId,
      SetsAssignedTo = setsAssignee,
      AssignedToId = assigneeId,
      SetsDocumentDate = setsDocumentDate,
      DocumentDate = documentDate,
      SetsDueDate = setsDueDate,
      DueDate = dueDate,
      SetsExpiresDate = setsExpiresDate,
      ExpiresDate = expiresDate,
    };
  }

  /// <summary>The name in a body of the field a <see cref="PropertyChange"/> is about.</summary>
  /// <exception cref="ArgumentException"><paramref name="field"/> is unknown.</exception>
  public static string NameOf(string field) => field switch
  {
    PropertyChange.TitleField => Title,
    PropertyChange.DocumentTypeField => DocumentTypeId,
    PropertyChange.StatusField => StatusId,
    PropertyChange.AssignedToField => AssignedToId,
    PropertyChange.DocumentDateField => DocumentDate,
    PropertyChange.DueDateField => DueDate,
    PropertyChange.ExpiresDateField => ExpiresDate,
    _ => throw new ArgumentException("Unknown property field.", nameof(field)),
  };

  /// <summary>Finds a property of an object by its name, case ignored.</summary>
  public static bool TryGetProperty(JsonElement root, string name, out JsonElement value)
  {
    foreach (JsonProperty property in root.EnumerateObject())
    {
      if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
      {
        value = property.Value;
        return true;
      }
    }

    value = default;
    return false;
  }

  // false only when the field is there and is neither text nor null.
  private static bool TryText(JsonElement root, string name, out bool sets, out string? text)
  {
    text = null;
    sets = TryGetProperty(root, name, out JsonElement value);
    if (!sets || value.ValueKind == JsonValueKind.Null)
    {
      return true;
    }

    if (value.ValueKind != JsonValueKind.String)
    {
      return false;
    }

    text = value.GetString();
    return true;
  }

  private static bool TryId(JsonElement root, string name, out bool sets, out Identity? id)
  {
    id = null;
    if (!TryText(root, name, out sets, out string? text))
    {
      return false;
    }

    if (text is null)
    {
      return true;
    }

    if (!Guid.TryParse(text, out Guid parsed))
    {
      return false;
    }

    id = Identity.FromGuid(parsed);
    return true;
  }

  private static bool TryDay(JsonElement root, string name, out bool sets, out DateOnly? day)
  {
    day = null;
    if (!TryText(root, name, out sets, out string? text))
    {
      return false;
    }

    if (text is null)
    {
      return true;
    }

    if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsed))
    {
      return false;
    }

    day = parsed;
    return true;
  }
}