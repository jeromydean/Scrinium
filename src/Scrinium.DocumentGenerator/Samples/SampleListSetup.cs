namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// Makes sure the document types, Tags and Access tags of <see cref="SampleLabels"/> exist, through the API as the dev
/// <c>admin</c>. What is missing is created; nothing existing is changed. A name that is archived or belongs to the
/// other kind of tag is reported and left out.
/// </summary>
internal sealed class SampleListSetup
{
  private const string AccessKind = "access";

  private readonly SeedAdminApi _api;
  private readonly TextWriter _output;

  /// <summary>Creates the setup.</summary>
  public SampleListSetup(SeedAdminApi api, TextWriter output)
  {
    ArgumentNullException.ThrowIfNull(api);
    ArgumentNullException.ThrowIfNull(output);
    _api = api;
    _output = output;
  }

  /// <summary>Creates what is missing and returns every usable id.</summary>
  /// <exception cref="HttpRequestException">The API refused a request or didn't answer.</exception>
  public async Task<SampleListIds> EnsureAsync(CancellationToken cancellationToken)
  {
    Dictionary<string, Guid> types = new(StringComparer.Ordinal);
    Dictionary<string, ListItem> existingTypes = ByName(await _api.SendAsync<List<ListItem>>(HttpMethod.Get, "api/document-types?includeArchived=true", null, cancellationToken));
    foreach (string name in SampleLabels.TypeNames)
    {
      if (!existingTypes.TryGetValue(name, out ListItem? type))
      {
        type = await _api.SendAsync<ListItem>(HttpMethod.Post, "api/admin/document-types", new { name }, cancellationToken);
      }

      await UseAsync(types, name, type, type.Archived ? "The document type '" + name + "' is archived" : null);
    }

    // Tags and Access tags share their names, and this list has both kinds.
    Dictionary<string, ListItem> existingTags = ByName(await _api.SendAsync<List<ListItem>>(HttpMethod.Get, "api/tags?includeArchived=true", null, cancellationToken));
    Dictionary<string, Guid> tags = new(StringComparer.Ordinal);
    foreach (SampleTag wanted in SampleLabels.Tags)
    {
      if (!existingTags.TryGetValue(wanted.Name, out ListItem? tag))
      {
        tag = await _api.SendAsync<ListItem>(HttpMethod.Post, "api/admin/tags", new { name = wanted.Name, color = wanted.Color }, cancellationToken);
      }

      string? problem = tag.Kind == AccessKind ? "'" + wanted.Name + "' is an Access tag here, not a Tag" : ArchivedTag(tag, wanted.Name);
      await UseAsync(tags, wanted.Name, tag, problem);
    }

    Dictionary<string, Guid> accessTags = new(StringComparer.Ordinal);
    foreach (SampleAccessTag wanted in SampleLabels.AccessTags)
    {
      string? problem = null;
      if (!existingTags.TryGetValue(wanted.Name, out ListItem? tag))
      {
        tag = await CreateAccessTagAsync(wanted, cancellationToken);
      }
      else
      {
        problem = tag.Kind != AccessKind ? "'" + wanted.Name + "' is a Tag here, not an Access tag" : ArchivedTag(tag, wanted.Name);
      }

      await UseAsync(accessTags, wanted.Name, tag, problem);
    }

    return new SampleListIds(types, tags, accessTags);
  }

  private async Task<ListItem> CreateAccessTagAsync(SampleAccessTag wanted, CancellationToken cancellationToken)
  {
    Dictionary<SampleGroup, Guid> groups = [];
    foreach (SampleGroup group in wanted.Grants.Select(g => g.Group).Concat(wanted.AddedBy).Concat(wanted.RemovedBy).Distinct())
    {
      groups[group] = await GroupAsync(group, cancellationToken);
    }

    object body = new
    {
      name = wanted.Name,
      color = wanted.Color,
      grants = wanted.Grants.Select(g => new { groupId = groups[g.Group], level = g.Level, keepReadAfterHandOff = g.KeepReadAfterHandOff }).ToList(),
      addedBy = wanted.AddedBy.Select(g => groups[g]).ToList(),
      removedBy = wanted.RemovedBy.Select(g => groups[g]).ToList(),
    };
    return await _api.SendAsync<ListItem>(HttpMethod.Post, "api/admin/access-tags", body, cancellationToken);
  }

  // The group's principal; registered under its Keycloak id when no member has signed in yet.
  private async Task<Guid> GroupAsync(SampleGroup wanted, CancellationToken cancellationToken)
  {
    string path = "api/principals?kinds=group&limit=50&query=" + Uri.EscapeDataString(wanted.Name);
    List<PrincipalItem> found = await _api.SendAsync<List<PrincipalItem>>(HttpMethod.Get, path, null, cancellationToken);
    PrincipalItem? group = found.FirstOrDefault(p => string.Equals(p.DisplayName, wanted.Name, StringComparison.OrdinalIgnoreCase));
    group ??= await _api.SendAsync<PrincipalItem>(HttpMethod.Post, "api/principals/groups", new { groupId = wanted.Id, displayName = wanted.Name }, cancellationToken);
    return group.Id;
  }

  private async Task UseAsync(Dictionary<string, Guid> ids, string name, ListItem item, string? problem)
  {
    if (problem is null)
    {
      ids[name] = item.Id;
      return;
    }

    await _output.WriteLineAsync(problem + "; the sample documents go without it.");
  }

  private static string? ArchivedTag(ListItem tag, string name) => tag.Archived ? "The tag '" + name + "' is archived" : null;

  // The API compares names without case.
  private static Dictionary<string, ListItem> ByName(IEnumerable<ListItem> items) =>
    items.DistinctBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);

  private sealed record ListItem(Guid Id, string Name, bool Archived, string? Kind = null);

  private sealed record PrincipalItem(Guid Id, string DisplayName);
}