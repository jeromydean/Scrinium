namespace Scrinium.DocumentGenerator.Samples;

/// <summary>The ids, by name, of the document types, Tags and Access tags uploads can use (see <see cref="SampleListSetup"/>).</summary>
/// <param name="Types">Document types.</param>
/// <param name="Tags">Tags.</param>
/// <param name="AccessTags">Access tags.</param>
public sealed record SampleListIds(IReadOnlyDictionary<string, Guid> Types, IReadOnlyDictionary<string, Guid> Tags, IReadOnlyDictionary<string, Guid> AccessTags)
{
  /// <summary>The type to upload with, or <c>null</c> when there is none or it was left out.</summary>
  public Guid? TypeIdOf(SampleLabelSet labels)
  {
    ArgumentNullException.ThrowIfNull(labels);
    return labels.TypeName is not null && Types.TryGetValue(labels.TypeName, out Guid id) ? id : null;
  }

  /// <summary>The Tags and Access tags to upload with, without those left out.</summary>
  public IReadOnlyList<Guid> TagIdsOf(SampleLabelSet labels)
  {
    ArgumentNullException.ThrowIfNull(labels);
    return [.. labels.TagNames.Where(Tags.ContainsKey).Select(name => Tags[name]), .. labels.AccessTagNames.Where(AccessTags.ContainsKey).Select(name => AccessTags[name])];
  }
}