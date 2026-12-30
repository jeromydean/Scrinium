using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// Turns the filter panel's options, their selection and a facets answer into each section's rows with their counts
/// (POC-6, decision 4). Short lists (document types) keep every option, with 0 when the answer lacks it.
/// Long lists (tags, uploaders, authors) keep the selected options plus the top <see cref="TopCount"/> by count, or up to
/// <see cref="ShowAllLimit"/> with "Show all". Without an answer every count is <c>null</c> and the lists are as before
/// counts existed, so the filters keep working. Archived types and tags are shown, and counted, only with "Show archived"
/// or when selected (decision 8). A left-out option (SEARCH-23) is listed like a selected one, without a count and after the counted ones.
/// </summary>
public static class FacetOptions
{
  /// <summary>How many of a long list's options show by count.</summary>
  public const int TopCount = 10;

  /// <summary>How many a long list asks for and shows with "Show all" (or "Show more").</summary>
  public const int ShowAllLimit = 200;

  /// <summary>How many document types show without "Show all", beside the selected ones (UI-41).</summary>
  public const int ShortCount = 5;

  /// <summary>The limit to ask the facets endpoint for: <see cref="ShowAllLimit"/> with "Show all", else <see cref="TopCount"/>.</summary>
  public static int Limit(bool showAll) => showAll ? ShowAllLimit : TopCount;

  /// <summary>Whether an option is listed at all: active, selected, left out, or archived with "Show archived".</summary>
  public static bool IsShown(MetadataFilterOption option, bool showArchived)
  {
    ArgumentNullException.ThrowIfNull(option);
    return !option.IsArchived || option.IsSet || showArchived;
  }

  /// <summary>
  /// The document type rows in list order with "No type" last, each counted (0 when the answer lacks it; <c>null</c>
  /// without an answer): the selected types and the <see cref="ShortCount"/> with the most documents, or every shown type with <paramref name="showAll"/>
  /// or without an answer (UI-41).
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
  public static FacetRows<MetadataFilterOption> DocumentTypes(IEnumerable<MetadataFilterOption> options, bool showArchived, SearchFacets? facets, bool showAll)
  {
    ArgumentNullException.ThrowIfNull(options);
    Dictionary<Guid, long>? counts = facets?.DocumentTypes.Where(t => t.Id is not null).GroupBy(t => t.Id.GetValueOrDefault()).ToDictionary(g => g.Key, g => g.Sum(t => t.Count));
    long? untyped = facets?.DocumentTypes.Where(t => t.Id is null).Sum(t => t.Count);
    List<MetadataFilterOption> rows = options.Where(o => IsShown(o, showArchived)).OrderBy(o => o.Id is null ? 1 : 0).ToList();
    foreach (MetadataFilterOption option in rows)
    {
      option.ShowCount(option.Id is Guid id ? CountOf(counts, id) : untyped);
    }

    // Without counts nothing is left out.
    return facets is null ? new FacetRows<MetadataFilterOption>(rows, false) : ShortList(rows, showAll);
  }

  /// <summary>
  /// Counts every file type and group (0 when the answer lacks it; <c>null</c> without an answer). A group's count is the
  /// server's own (UI-46): adding up its types would count a document with a DOC and a DOCX twice.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="groups"/> is null.</exception>
  public static void CountFileTypes(IEnumerable<FileTypeGroupOption> groups, SearchFacets? facets)
  {
    ArgumentNullException.ThrowIfNull(groups);
    Dictionary<string, long>? counts = facets?.FileTypes.GroupBy(t => t.ContentType, StringComparer.OrdinalIgnoreCase)
      .ToDictionary(g => g.Key, g => g.Sum(t => t.Count), StringComparer.OrdinalIgnoreCase);
    Dictionary<string, long>? groupCounts = facets?.FileTypeGroups?.GroupBy(g => g.Group, StringComparer.Ordinal)
      .ToDictionary(g => g.Key, g => g.Sum(t => t.Count), StringComparer.Ordinal);
    foreach (FileTypeGroupOption group in groups)
    {
      group.ShowCount(CountOf(groupCounts, group.Group.Key));
      foreach (SearchFileTypeOption type in group.Types)
      {
        type.ShowCount(CountOf(counts, type.FileType.ContentType));
      }
    }
  }

  // The set types and the ShortCount others with the most documents (count above 0, ties in list order). They keep their
  // list order, so ticking one never moves a row. HasMore also says so with showAll,
  // so "Show less" is offered only when it would shorten the list.
  private static FacetRows<MetadataFilterOption> ShortList(List<MetadataFilterOption> options, bool showAll)
  {
    HashSet<MetadataFilterOption> top = options.Where(o => o.Count > 0).OrderByDescending(o => o.Count).Take(ShortCount).ToHashSet();
    List<MetadataFilterOption> rows = options.Where(o => o.IsKept || top.Contains(o)).ToList();
    return new FacetRows<MetadataFilterOption>(showAll ? options : rows, rows.Count < options.Count);
  }

  /// <summary>
  /// The tag rows: the selected tags and the top <see cref="TopCount"/> (count above 0), or up to
  /// <see cref="ShowAllLimit"/> with <paramref name="showAll"/>, most documents first. Without an answer: every shown tag
  /// in list order. <see cref="FacetRows{T}.HasMore"/> says whether "Show all" would add any.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
  public static FacetRows<MetadataFilterOption> Tags(IEnumerable<MetadataFilterOption> options, bool showArchived, SearchFacets? facets, bool showAll)
  {
    ArgumentNullException.ThrowIfNull(options);
    List<MetadataFilterOption> shown = options.Where(o => IsShown(o, showArchived)).ToList();
    if (facets is null)
    {
      foreach (MetadataFilterOption option in shown)
      {
        option.ShowCount(null);
      }

      return new FacetRows<MetadataFilterOption>(shown, false);
    }

    Dictionary<Guid, long> counts = facets.Tags.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.Sum(t => t.Count));
    foreach (MetadataFilterOption option in shown)
    {
      option.ShowCount(option.Id is Guid id ? counts.GetValueOrDefault(id) : 0);
    }

    HashSet<Guid> kept = shown.Where(o => o.IsKept).Select(o => o.Id).OfType<Guid>().ToHashSet();
    List<MetadataFilterOption> ranked = shown.Where(o => !o.IsKept && o.Count > 0).OrderByDescending(o => o.Count).ThenBy(o => o.Name, StringComparer.CurrentCulture).ToList();
    int limit = Limit(showAll);
    List<MetadataFilterOption> rows = shown.Where(o => o.IsKept).Concat(ranked.Take(limit))
      .OrderByDescending(o => o.Count).ThenBy(o => o.Name, StringComparer.CurrentCulture).ToList();

    // More exist when some known tag was left out, or when the answer's top list was full (the index may hold more).
    bool hasMore = !showAll && (ranked.Count > limit || facets.Tags.Count(t => !kept.Contains(t.Id)) >= limit);
    return new FacetRows<MetadataFilterOption>(rows, hasMore);
  }

  /// <summary>
  /// The "Uploaded by" rows: "Me" first (with its count, even 0), then the selected people and the top
  /// <see cref="TopCount"/> uploaders (count above 0), or up to <see cref="ShowAllLimit"/> with <paramref name="showAll"/>,
  /// most documents first. A selected person the answer lacks stays, with 0. Without an answer: "Me" and the selected
  /// people, without counts. Names come only from the answer's uploaders, never a directory (decision 5).
  /// </summary>
  /// <param name="known">The options made so far (the caller, the selected people, earlier uploaders).</param>
  /// <param name="facets">The facets answer, or <c>null</c>.</param>
  /// <param name="showAll">Whether "Show more" is on.</param>
  /// <param name="create">Makes the option of an uploader <paramref name="known"/> lacks.</param>
  /// <exception cref="ArgumentNullException"><paramref name="known"/> or <paramref name="create"/> is null.</exception>
  public static FacetRows<UploaderFilterOption> Uploaders(IEnumerable<UploaderFilterOption> known, SearchFacets? facets, bool showAll, Func<FacetUploader, UploaderFilterOption> create)
  {
    ArgumentNullException.ThrowIfNull(known);
    ArgumentNullException.ThrowIfNull(create);
    Dictionary<string, UploaderFilterOption> options = known.GroupBy(o => o.PrincipalId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
    if (facets is null)
    {
      List<UploaderFilterOption> plain = options.Values.Where(o => o.IsMe || o.IsSet).OrderBy(o => o.IsMe ? 0 : 1).ThenBy(o => o.Name, StringComparer.CurrentCulture).ToList();
      foreach (UploaderFilterOption option in plain)
      {
        option.ShowCount(null);
      }

      return new FacetRows<UploaderFilterOption>(plain, false);
    }

    foreach (UploaderFilterOption option in options.Values)
    {
      option.ShowCount(0);
    }

    UploaderFilterOption? me = options.Values.FirstOrDefault(o => o.IsMe);
    foreach (FacetUploader uploader in facets.UploadedBy)
    {
      if (!options.TryGetValue(uploader.PrincipalId, out UploaderFilterOption? option))
      {
        option = create(uploader);
        options[uploader.PrincipalId] = option;
      }
      else if (!option.IsMe && !string.IsNullOrWhiteSpace(uploader.DisplayName))
      {
        option.Name = uploader.DisplayName;
      }

      option.ShowCount(uploader.Count);
      if (uploader.IsMe || option.IsMe)
      {
        me = option;
      }
    }

    List<UploaderFilterOption> others = options.Values.Where(o => o != me).ToList();
    List<UploaderFilterOption> ranked = others.Where(o => !o.IsKept && o.Count > 0).OrderByDescending(o => o.Count).ThenBy(o => o.Name, StringComparer.CurrentCulture).ToList();
    int limit = Limit(showAll);
    List<UploaderFilterOption> rows = me is null ? [] : [me];
    rows.AddRange(others.Where(o => o.IsKept).Concat(ranked.Take(limit)).OrderByDescending(o => o.Count).ThenBy(o => o.Name, StringComparer.CurrentCulture));
    bool hasMore = !showAll && (ranked.Count > limit || facets.UploadedBy.Count(u => !u.IsMe && !options[u.PrincipalId].IsKept) >= limit);
    return new FacetRows<UploaderFilterOption>(rows, hasMore);
  }

  /// <summary>
  /// The Author rows (UI-46): the selected names and the top <see cref="TopCount"/>, or up to <see cref="ShowAllLimit"/>
  /// with <paramref name="showAll"/>, most documents first. A selected name the answer lacks stays, with 0. Without an
  /// answer: the selected names, without counts.
  /// </summary>
  /// <param name="known">The options made so far.</param>
  /// <param name="facets">The facets answer, or <c>null</c>.</param>
  /// <param name="showAll">Whether "Show more" is on.</param>
  /// <param name="create">Makes the option of a name <paramref name="known"/> lacks.</param>
  /// <exception cref="ArgumentNullException"><paramref name="known"/> or <paramref name="create"/> is null.</exception>
  public static FacetRows<AuthorFilterOption> Authors(IEnumerable<AuthorFilterOption> known, SearchFacets? facets, bool showAll, Func<string, AuthorFilterOption> create)
  {
    ArgumentNullException.ThrowIfNull(known);
    ArgumentNullException.ThrowIfNull(create);
    Dictionary<string, AuthorFilterOption> options = known.ToDictionary(o => o.Name, StringComparer.Ordinal);
    if (facets?.Authors is not { } authors)
    {
      foreach (AuthorFilterOption option in options.Values)
      {
        option.ShowCount(null);
      }

      return new FacetRows<AuthorFilterOption>(options.Values.Where(o => o.IsSet).OrderBy(o => o.Name, StringComparer.CurrentCulture).ToList(), false);
    }

    foreach (AuthorFilterOption option in options.Values)
    {
      option.ShowCount(0);
    }

    foreach (FacetAuthor author in authors.Where(a => !string.IsNullOrWhiteSpace(a.Name)))
    {
      if (!options.TryGetValue(author.Name, out AuthorFilterOption? option))
      {
        option = create(author.Name);
        options[author.Name] = option;
      }

      option.ShowCount(author.Count);
    }

    List<AuthorFilterOption> ranked = options.Values.Where(o => !o.IsKept && o.Count > 0).OrderByDescending(o => o.Count).ThenBy(o => o.Name, StringComparer.CurrentCulture).ToList();
    int limit = Limit(showAll);
    List<AuthorFilterOption> rows = options.Values.Where(o => o.IsKept).Concat(ranked.Take(limit))
      .OrderByDescending(o => o.Count).ThenBy(o => o.Name, StringComparer.CurrentCulture).ToList();
    return new FacetRows<AuthorFilterOption>(rows, !showAll && ranked.Count >= limit);
  }

  private static long? CountOf<TKey>(Dictionary<TKey, long>? counts, TKey key)
    where TKey : notnull =>
    counts is null ? null : counts.GetValueOrDefault(key);
}