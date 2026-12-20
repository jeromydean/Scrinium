namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>
/// The Schema API commands that bring a core to the required schema, computed by
/// <see cref="SolrSchemaModel.PlanEnsure"/> or <see cref="SolrSchemaModel.PlanRebuild"/>.
/// </summary>
/// <param name="DeleteCopyFields">Copy-field directives to delete (they would block deleting or keep feeding a field).</param>
/// <param name="AddFieldTypes">Field types to add.</param>
/// <param name="ReplaceFieldTypes">Field types to replace because their definition differs.</param>
/// <param name="DeleteFields">Retired fields to delete.</param>
/// <param name="AddFields">Fields to add.</param>
/// <param name="ReplaceFields">Fields to replace because their type or multi-valuedness differs.</param>
public sealed record SolrSchemaPlan(
  IReadOnlyList<SolrCopyFieldDefinition> DeleteCopyFields,
  IReadOnlyList<SolrFieldTypeDefinition> AddFieldTypes,
  IReadOnlyList<SolrFieldTypeDefinition> ReplaceFieldTypes,
  IReadOnlyList<string> DeleteFields,
  IReadOnlyList<SolrFieldDefinition> AddFields,
  IReadOnlyList<SolrFieldDefinition> ReplaceFields)
{
  /// <summary>Whether the core already matches, so nothing needs to be sent.</summary>
  public bool IsEmpty =>
    DeleteCopyFields.Count == 0 && AddFieldTypes.Count == 0 && ReplaceFieldTypes.Count == 0
    && DeleteFields.Count == 0 && AddFields.Count == 0 && ReplaceFields.Count == 0;

  /// <summary>
  /// Returns the body of one Schema API request. Solr runs the commands in order: copy-field directives
  /// go first (a field they refer to can't be deleted), then field types (fields may use them), then fields.
  /// Empty commands are left out.
  /// </summary>
  /// <returns>Command name to command values, in the order Solr must run them.</returns>
  public IReadOnlyList<KeyValuePair<string, object[]>> ToCommands()
  {
    List<KeyValuePair<string, object[]>> commands = [];
    Add(commands, "delete-copy-field", DeleteCopyFields.Select(c => (object)new { source = c.Source, dest = c.Dest }));
    Add(commands, "add-field-type", AddFieldTypes.Select(DescribeType));
    Add(commands, "replace-field-type", ReplaceFieldTypes.Select(DescribeType));
    Add(commands, "delete-field", DeleteFields.Select(name => (object)new { name }));
    Add(commands, "add-field", AddFields.Select(DescribeField));
    Add(commands, "replace-field", ReplaceFields.Select(DescribeField));
    return commands;
  }

  private static void Add(List<KeyValuePair<string, object[]>> commands, string name, IEnumerable<object> values)
  {
    object[] array = values.ToArray();
    if (array.Length > 0)
    {
      commands.Add(new KeyValuePair<string, object[]>(name, array));
    }
  }

  private static object DescribeField(SolrFieldDefinition field) =>
    new { name = field.Name, type = field.Type, multiValued = field.MultiValued, indexed = true, stored = true };

  private static object DescribeType(SolrFieldTypeDefinition type)
  {
    Dictionary<string, object> value = new()
    {
      ["name"] = type.Name,
      ["class"] = type.Class,
    };
    if (type.Analyzer is not null)
    {
      value["analyzer"] = type.Analyzer;
    }

    return value;
  }
}