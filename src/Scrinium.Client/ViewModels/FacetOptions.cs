using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// Turns the filter panel's options, their selection and a facets answer into each section's rows with their counts
/// (POC-6, decision 4). Short lists (document types, file types) keep every option, with 0 when the answer lacks it.
/// Long lists (tags, uploaders) keep the selected options plus the top <see cref="TopCount"/> by count, or up to
/// <see cref="ShowAllLimit"/> with "Show all". Without an answer every count is <c>null</c> and the lists are as before
/// counts existed, so the filters keep working. Archived types and tags are shown, and counted, only with "Show archived"
/// or when selected (decision 8).
/// </summary>
public static class FacetOptions
{
  /// <summary>How many of a long list's options show by count.</summary>
  public const int TopCount = 10;

  /// <summary>How many a long list asks for and shows with "Show all" (or "Show more").</summary>
  public const int ShowAllLimit = 200;

  /// <summary>How many document types and file types show without "Show all", beside the selected ones (UI-41).</summary>
  public const int ShortCount = 5;

  /// <summary>The limit to ask the facets endpoint for: <see cref="ShowAllLimit"/> with "Show all", else <see cref="TopCount"/>.</summary>
  public static int Limit(bool showAll) => showAll ? ShowAllLimit : TopCount;

  /// <summary>Whether an option is listed at all: active, selected, or archived with "Show archived".</summary>
  public static bool IsShown(MetadataFilterOption option, bool showArchived)
  {
    ArgumentNullException.ThrowIfNull(option);
    return !option.IsArchived || option.IsSelected || showArchived;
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
      option.Count = option.Id is Guid id ? CountOf(counts, id) : untyped;
    }

    return ShortList(rows, o => o.Count, o => o.IsSelected, showAll);
  }

  /// <summary>
  /// Counts every file type option by its content type (0 when the answer lacks it; <c>null</c> without an answer) and
  /// returns the rows: the selected types and the <see cref="ShortCount"/> with the most documents, or every type with <paramref name="showAll"/> or
  /// without an answer (UI-41).
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
  public static FacetRows<SearchFileTypeOption> FileTypes(IReadOnlyList<SearchFileTypeOption> options, SearchFacets? facets, bool showAll)
  {
    ArgumentNullException.ThrowIfNull(options);
    Dictionary<string, long>? counts = facets?.FileTypes.GroupBy(t => t.ContentType, StringComparer.OrdinalIgnoreCase)
      .ToDictionary(g => g.Key, g => g.Sum(t => t.Count), StringComparer.OrdinalIgnoreCase);
    foreach (SearchFileTypeOption option in options)
    {
      option.Count = CountOf(counts, option.FileType.ContentType);
    }

    return ShortList(options, o => o.Count, o => o.IsSelected, showAll);
  }

  // The selected options and the ShortCount with the most documents (count above 0, ties in list order). They keep their
  // list order, so ticking one never moves a row. Without counts nothing is left out. HasMore also says so with showAll,
  // so "Show less" is offered only when it would shorten the list.
  private static FacetRows<T> ShortList<T>(IReadOnlyList<T> options, Func<T, long?> count, Func<T, bool> isSelected, bool showAll)
    where T : class
  {
    if (options.Any(o => count(o) is null))
    {
      return new FacetRows<T>(options, false);
    }

    HashSet<T> top = options.Where(o => count(o) > 0).OrderByDescending(count).Take(ShortCount).ToHashSet();
    List<T> rows = options.Where(o => isSelected(o) || top.Contains(o)).ToList();
    return new FacetRows<T>(showAll ? options : rows, rows.Count < options.Count);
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
        option.Count = null;
      }

      return new FacetRows<MetadataFilterOption>(shown, false);
    }

    Dictionary<Guid, long> counts = facets.Tags.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.Sum(t => t.Count));
    foreach (MetadataFilterOption option in shown)
    {
      option.Count = option.Id is Guid id ? counts.GetValueOrDefault(id) : 0;
    }

    HashSet<Guid> selected = shown.Where(o => o.IsSelected).Select(o => o.Id).OfType<Guid>().ToHashSet();
    List<MetadataFilterOption> ranked = shown.Where(o => !o.IsSelected && o.Count > 0).OrderByDescending(o => o.Count).ThenBy(o => o.Name, StringComparer.CurrentCulture).ToList();
    int limit = Limit(showAll);
    List<MetadataFilterOption> rows = shown.Where(o => o.IsSelected).Concat(ranked.Take(limit))
      .OrderByDescending(o => o.Count).ThenBy(o => o.Name, StringComparer.CurrentCulture).ToList();

    // More exist when some known tag was left out, or when the answer's top list was full (the index may hold more).
    bool hasMore = !showAll && (ranked.Count > limit || facets.Tags.Count(t => !selected.Contains(t.Id)) >= limit);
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
      List<UploaderFilterOption> plain = options.Values.Where(o => o.IsMe || o.IsSelected).OrderBy(o => o.IsMe ? 0 : 1).ThenBy(o => o.Name, StringComparer.CurrentCulture).ToList();
      foreach (UploaderFilterOption option in plain)
      {
        option.Count = null;
      }

      return new FacetRows<UploaderFilterOption>(plain, false);
    }

    foreach (UploaderFilterOption option in options.Values)
    {
      option.Count = 0;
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

      option.Count = uploader.Count;
      if (uploader.IsMe || option.IsMe)
      {
        me = option;
      }
    }

    List<UploaderFilterOption> others = options.Values.Where(o => o != me).ToList();
    List<UploaderFilterOption> ranked = others.Where(o => !o.IsSelected && o.Count > 0).OrderByDescending(o => o.Count).ThenBy(o => o.Name, StringComparer.CurrentCulture).ToList();
    int limit = Limit(showAll);
    List<UploaderFilterOption> rows = me is null ? [] : [me];
    rows.AddRange(others.Where(o => o.IsSelected).Concat(ranked.Take(limit)).OrderByDescending(o => o.Count).ThenBy(o => o.Name, StringComparer.CurrentCulture));
    bool hasMore = !showAll && (ranked.Count > limit || facets.UploadedBy.Count(u => !u.IsMe && !(options[u.PrincipalId].IsSelected)) >= limit);
    return new FacetRows<UploaderFilterOption>(rows, hasMore);
  }

  private static long? CountOf<TKey>(Dictionary<TKey, long>? counts, TKey key)
    where TKey : notnull =>
    counts is null ? null : counts.GetValueOrDefault(key);
}