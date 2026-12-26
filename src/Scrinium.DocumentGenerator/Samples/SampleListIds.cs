namespace Scrinium.DocumentGenerator.Samples;

/// <summary>The ids, by name, of the document types, Tags and Access tags uploads can use (see <see cref="SampleListSetup"/>).</summary>
/// <param name="Types">Document types.</param>
/// <param name="Tags">Tags.</param>
/// <param name="AccessTags">Access tags.</param>
/// <param name="Statuses">The statuses of each document type (WORK-1): by type name, then by status name.</param>
/// <param name="Assignees">The people and groups documents are assigned to, by the names of <see cref="SampleWork"/>.</param>
public sealed record SampleListIds(
  IReadOnlyDictionary<string, Guid> Types,
  IReadOnlyDictionary<string, Guid> Tags,
  IReadOnlyDictionary<string, Guid> AccessTags,
  IReadOnlyDictionary<string, IReadOnlyDictionary<string, Guid>> Statuses,
  IReadOnlyDictionary<string, Guid> Assignees)
{
  /// <summary>The type to upload with, or <c>null</c> when there is none or it was left out.</summary>
  public Guid? TypeIdOf(SampleLabelSet labels)
  {
    ArgumentNullException.ThrowIfNull(labels);
    return labels.TypeName is not null && Types.TryGetValue(labels.TypeName, out Guid id) ? id : null;
  }

  /// <summary>The status to set, or <c>null</c> when there is none or the type here doesn't have it.</summary>
  public Guid? StatusIdOf(SampleLabelSet labels, SampleWorkSet work)
  {
    ArgumentNullException.ThrowIfNull(labels);
    ArgumentNullException.ThrowIfNull(work);
    return labels.TypeName is not null && work.StatusName is not null
      && Statuses.TryGetValue(labels.TypeName, out IReadOnlyDictionary<string, Guid>? ofType) && ofType.TryGetValue(work.StatusName, out Guid id) ? id : null;
  }

  /// <summary>Who to assign the document to, or <c>null</c> for nobody.</summary>
  public Guid? AssigneeIdOf(SampleWorkSet work)
  {
    ArgumentNullException.ThrowIfNull(work);
    return work.Assignee is not null && Assignees.TryGetValue(work.Assignee, out Guid id) ? id : null;
  }

  /// <summary>The Tags and Access tags to upload with, without those left out.</summary>
  public IReadOnlyList<Guid> TagIdsOf(SampleLabelSet labels)
  {
    ArgumentNullException.ThrowIfNull(labels);
    return [.. labels.TagNames.Where(Tags.ContainsKey).Select(name => Tags[name]), .. labels.AccessTagNames.Where(AccessTags.ContainsKey).Select(name => AccessTags[name])];
  }
}