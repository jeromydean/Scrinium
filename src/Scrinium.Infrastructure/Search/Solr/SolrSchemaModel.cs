namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>
/// A schema the code requires: field types, fields and retired fields. <see cref="SolrSchema.Current"/>
/// is the real one; tests build others. Solr's predefined fields (<see cref="PredefinedFields"/>) are
/// never added, replaced or deleted, even when listed here.
/// </summary>
public sealed class SolrSchemaModel
{
  /// <summary>The command that rebuilds the index; named in conflict messages.</summary>
  public const string RebuildCommand = "dotnet run --project src/Scrinium.Worker -- rebuild-search-index";

  /// <summary>Fields every Solr core defines itself.</summary>
  public static IReadOnlySet<string> PredefinedFields { get; } =
    new HashSet<string>(["id", "_version_", "_root_", "_nest_path_", "_text_"], StringComparer.Ordinal);

  /// <summary>Creates a schema model.</summary>
  /// <param name="fieldTypes">The field types the fields need, beyond Solr's built-in ones.</param>
  /// <param name="fields">The fields the search service writes.</param>
  /// <param name="retiredFields">Fields the code no longer writes; a rebuild deletes them.</param>
  public SolrSchemaModel(
    IReadOnlyList<SolrFieldTypeDefinition> fieldTypes,
    IReadOnlyList<SolrFieldDefinition> fields,
    IReadOnlyList<string> retiredFields)
  {
    ArgumentNullException.ThrowIfNull(fieldTypes);
    ArgumentNullException.ThrowIfNull(fields);
    ArgumentNullException.ThrowIfNull(retiredFields);
    FieldTypes = fieldTypes;
    Fields = fields.Where(f => !PredefinedFields.Contains(f.Name)).ToList();
    RetiredFields = retiredFields.Where(name => !PredefinedFields.Contains(name)).ToList();
  }

  /// <summary>The required field types.</summary>
  public IReadOnlyList<SolrFieldTypeDefinition> FieldTypes { get; }

  /// <summary>The required fields, without predefined ones.</summary>
  public IReadOnlyList<SolrFieldDefinition> Fields { get; }

  /// <summary>The retired fields, without predefined ones.</summary>
  public IReadOnlyList<string> RetiredFields { get; }

  /// <summary>
  /// Plans the normal start: add what's missing, change nothing else. Retired fields are left alone.
  /// </summary>
  /// <param name="existingFields">The fields the core has now.</param>
  /// <param name="existingFieldTypes">The field types the core has now.</param>
  /// <returns>A plan with only additions: field types first, then fields.</returns>
  /// <exception cref="InvalidOperationException">A required field or field type exists with another definition.</exception>
  public SolrSchemaPlan PlanEnsure(IEnumerable<SolrFieldDefinition> existingFields, IEnumerable<SolrFieldTypeDefinition> existingFieldTypes)
  {
    Comparison comparison = Compare(existingFields, existingFieldTypes);
    List<string> conflicts =
    [
      .. comparison.DifferentTypes.Select(t => $"field type {t.Current.Name} has another class or analyzer"),
      .. comparison.DifferentFields.Select(f => $"{f.Current.Name} is {Describe(f.Current)}, expected {Describe(f.Required)}"),
    ];

    if (conflicts.Count > 0)
    {
      throw new InvalidOperationException(
        "The Solr core has fields with the wrong definition (probably guessed by schemaless mode): "
        + string.Join("; ", conflicts)
        + ". Run `" + RebuildCommand + "` with the Worker stopped.");
    }

    return new SolrSchemaPlan([], comparison.MissingTypes, [], [], comparison.MissingFields, []);
  }

  /// <summary>
  /// Plans a rebuild of an emptied core: add what's missing, replace what differs, delete retired fields,
  /// and delete copy-field directives from or to a required or retired field (schemaless mode adds them,
  /// e.g. <c>name</c> to <c>name_str</c>, and a field they refer to can't be deleted).
  /// </summary>
  /// <param name="existingFields">The fields the core has now.</param>
  /// <param name="existingFieldTypes">The field types the core has now.</param>
  /// <param name="existingCopyFields">The copy-field directives the core has now.</param>
  /// <returns>The plan.</returns>
  public SolrSchemaPlan PlanRebuild(
    IEnumerable<SolrFieldDefinition> existingFields,
    IEnumerable<SolrFieldTypeDefinition> existingFieldTypes,
    IEnumerable<SolrCopyFieldDefinition> existingCopyFields)
  {
    ArgumentNullException.ThrowIfNull(existingCopyFields);
    List<SolrFieldDefinition> existingFieldList = existingFields?.ToList() ?? throw new ArgumentNullException(nameof(existingFields));
    Comparison comparison = Compare(existingFieldList, existingFieldTypes);

    HashSet<string> present = existingFieldList.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
    List<string> toDelete = RetiredFields.Where(present.Contains).ToList();

    HashSet<string> ours = Fields.Select(f => f.Name).Concat(RetiredFields).ToHashSet(StringComparer.Ordinal);
    List<SolrCopyFieldDefinition> copyFieldsToDelete = existingCopyFields
      .Where(c => ours.Contains(c.Source) || ours.Contains(c.Dest))
      .ToList();

    return new SolrSchemaPlan(
      copyFieldsToDelete,
      comparison.MissingTypes,
      comparison.DifferentTypes.Select(t => t.Required).ToList(),
      toDelete,
      comparison.MissingFields,
      comparison.DifferentFields.Select(f => f.Required).ToList());
  }

  private Comparison Compare(IEnumerable<SolrFieldDefinition> existingFields, IEnumerable<SolrFieldTypeDefinition> existingFieldTypes)
  {
    ArgumentNullException.ThrowIfNull(existingFields);
    ArgumentNullException.ThrowIfNull(existingFieldTypes);

    Dictionary<string, SolrFieldDefinition> fieldsByName = existingFields.ToDictionary(f => f.Name, StringComparer.Ordinal);
    Dictionary<string, SolrFieldTypeDefinition> typesByName = existingFieldTypes.ToDictionary(t => t.Name, StringComparer.Ordinal);
    Comparison result = new();

    foreach (SolrFieldTypeDefinition required in FieldTypes)
    {
      if (!typesByName.TryGetValue(required.Name, out SolrFieldTypeDefinition? current))
      {
        result.MissingTypes.Add(required);
      }
      else if (!current.Matches(required))
      {
        result.DifferentTypes.Add((current, required));
      }
    }

    foreach (SolrFieldDefinition required in Fields)
    {
      if (!fieldsByName.TryGetValue(required.Name, out SolrFieldDefinition? current))
      {
        result.MissingFields.Add(required);
      }
      else if (current != required)
      {
        result.DifferentFields.Add((current, required));
      }
    }

    return result;
  }

  private static string Describe(SolrFieldDefinition field) =>
    field.MultiValued ? field.Type + " (multi-valued)" : field.Type;

  private sealed class Comparison
  {
    public List<SolrFieldTypeDefinition> MissingTypes { get; } = [];
    public List<(SolrFieldTypeDefinition Current, SolrFieldTypeDefinition Required)> DifferentTypes { get; } = [];
    public List<SolrFieldDefinition> MissingFields { get; } = [];
    public List<(SolrFieldDefinition Current, SolrFieldDefinition Required)> DifferentFields { get; } = [];
  }
}