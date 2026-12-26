using System.Text.Json.Nodes;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// The two requests of a search (SEARCH-24). The first runs on the bundles' entries and decides which bundles match, their
/// order and the total: every word must be somewhere in the bundle, a phrase on one page. The second runs on the pages of
/// the bundles of one result page only, and finds each bundle's best page, snippet and matching pages: any word is enough.
/// Both carry the caller's access filter.
/// </summary>
public static class OpenSearchBundleQuery
{
  /// <summary>
  /// How far apart the words may be to count as close together, in words: a long page fits in it, and it stays below
  /// <see cref="OpenSearchMapping.PageGap"/>, so words on two pages never do. The difference makes up for the stop words that
  /// query text loses.
  /// </summary>
  public const int TogetherSlop = 2_000;

  /// <summary>
  /// The score added when one page has all the words. A fixed amount above usual text scores, and below
  /// <see cref="OpenSearchMainQuery.TitleMatchBonus"/>: a sloppy phrase's own score fades to almost nothing over a hundred words.
  /// </summary>
  public const int TogetherBonus = 50;

  /// <summary>
  /// Builds the first request, or <c>null</c> when <paramref name="tokens"/> has no usable token (the search must then
  /// return nothing).
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static JsonObject? BuildEntriesBody(SheetSearchRequest request, SearchQueryTerms terms, IEnumerable<string> tokens)
  {
    ArgumentNullException.ThrowIfNull(request);
    ArgumentNullException.ThrowIfNull(terms);
    ArgumentNullException.ThrowIfNull(tokens);

    JsonObject? accessFilter = OpenSearchSearchService.BuildTermsFilter(OpenSearchFields.AccessTokensField, tokens);
    if (accessFilter is null)
    {
      return null;
    }

    JsonArray filters = new(accessFilter, KindFilter(OpenSearchFields.EntryKindBundle));
    foreach (JsonObject filter in OpenSearchSearchService.BuildFilters(request.Filters, request.TimeZoneId, request.Work))
    {
      filters.Add(filter);
    }

    JsonObject main = new()
    {
      ["must"] = OpenSearchMainQuery.Build(request.Query, OpenSearchFields.BundleTextField),
      ["filter"] = filters,
    };
    JsonArray bonuses = new();
    if (OpenSearchMainQuery.BuildTitleBonus(request.Query) is JsonObject titleBonus)
    {
      bonuses.Add(titleBonus);
    }

    if (terms.TogetherWords.Count > 0)
    {
      bonuses.Add(TogetherClause(terms.TogetherWords));
    }

    if (bonuses.Count > 0)
    {
      main["should"] = bonuses;
    }

    return new JsonObject
    {
      ["from"] = request.Offset,
      ["size"] = request.Limit,
      ["query"] = new JsonObject { ["bool"] = main },
      ["sort"] = BuildSort(request),
      ["_source"] = OpenSearchSearchService.HitSource(),

      // One entry per bundle, so this counts bundles, exactly.
      ["track_total_hits"] = true,
    };
  }

  /// <summary>
  /// Builds the second request for the bundles <paramref name="bundleIds"/>, or <c>null</c> when <paramref name="tokens"/> has
  /// no usable token. The request's filters aren't repeated: they chose the bundles, and a page of another file in one of
  /// them may hold the words.
  /// </summary>
  /// <param name="pageText">What to look for on the pages (<see cref="SearchQueryTerms.PageText"/>).</param>
  /// <param name="bundleIds">The bundles of the result page.</param>
  /// <param name="matchingPages">How many matching pages to list per bundle; 0 lists and counts none.</param>
  /// <param name="tokens">The caller's access tokens.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="pageText"/> is blank or there are no bundles.</exception>
  public static JsonObject? BuildPagesBody(string pageText, IReadOnlyCollection<string> bundleIds, int matchingPages, IEnumerable<string> tokens)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(pageText);
    ArgumentNullException.ThrowIfNull(bundleIds);
    ArgumentNullException.ThrowIfNull(tokens);
    JsonObject bundles = OpenSearchSearchService.BuildTermsFilter(OpenSearchFields.BundleIdField, bundleIds)
      ?? throw new ArgumentException("At least one bundle is needed.", nameof(bundleIds));

    JsonObject? accessFilter = OpenSearchSearchService.BuildTermsFilter(OpenSearchFields.AccessTokensField, tokens);
    if (accessFilter is null)
    {
      return null;
    }

    JsonObject collapse = new() { ["field"] = OpenSearchFields.BundleIdField };
    if (OpenSearchSearchService.BuildMatchingPagesInnerHits(matchingPages, hasQuery: true) is JsonObject innerHits)
    {
      collapse["inner_hits"] = innerHits;
    }

    return new JsonObject
    {
      ["size"] = bundleIds.Count,
      ["query"] = new JsonObject
      {
        ["bool"] = new JsonObject
        {
          ["must"] = new JsonObject
          {
            ["simple_query_string"] = new JsonObject
            {
              ["query"] = pageText,
              ["fields"] = new JsonArray(OpenSearchFields.PageTextField, OpenSearchFields.BarcodesField),
              ["default_operator"] = "or",
              ["flags"] = OpenSearchMainQuery.Flags,
            },
          },
          ["filter"] = new JsonArray(accessFilter, KindFilter(OpenSearchFields.EntryKindSheet), bundles),
        },
      },
      ["collapse"] = collapse,
      ["sort"] = OpenSearchSearchService.BuildSort(SearchSort.Relevance, hasQuery: true),
      ["_source"] = OpenSearchSearchService.HitSource(),
      ["track_total_hits"] = false,
      ["highlight"] = OpenSearchSearchService.BuildHighlight(),
    };
  }

  /// <summary>The filter that keeps only documents of one kind (<see cref="OpenSearchFields.EntryKindField"/>).</summary>
  /// <exception cref="ArgumentException"><paramref name="kind"/> is blank.</exception>
  public static JsonObject KindFilter(string kind)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(kind);
    return new JsonObject { ["term"] = new JsonObject { [OpenSearchFields.EntryKindField] = kind } };
  }

  /// <summary>
  /// Joins the two answers: a bundle's page, snippet and matching pages come from <paramref name="pages"/> when one of its pages
  /// has a word, otherwise its first page is shown without a snippet. The file's facts come from that page too, except under a
  /// sort by one of them, where the row must show the value it was sorted by. Without words to find, every page counts as matching.
  /// </summary>
  /// <param name="request">The search.</param>
  /// <param name="terms">Its words.</param>
  /// <param name="entries">The first request's answer.</param>
  /// <param name="pages">The second request's hits; empty when it wasn't sent.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static SheetSearchResult Merge(SheetSearchRequest request, SearchQueryTerms terms, SheetSearchResult entries, IReadOnlyList<SheetSearchHit> pages)
  {
    ArgumentNullException.ThrowIfNull(request);
    ArgumentNullException.ThrowIfNull(terms);
    ArgumentNullException.ThrowIfNull(entries);
    ArgumentNullException.ThrowIfNull(pages);

    Dictionary<Core.ValueObjects.Identity, SheetSearchHit> pageOfBundle = pages.ToDictionary(p => p.BundleId);
    bool showsPageFacts = request.Sort is SearchSort.Relevance
      or SearchSort.DocumentNumberAscending or SearchSort.DocumentNumberDescending
      or SearchSort.PagesAscending or SearchSort.PagesDescending
      or SearchSort.DueAscending or SearchSort.DueDescending
      or SearchSort.DocumentDateAscending or SearchSort.DocumentDateDescending;
    List<SheetSearchHit> hits = [];
    foreach (SheetSearchHit entry in entries.Hits)
    {
      if (!pageOfBundle.TryGetValue(entry.BundleId, out SheetSearchHit? page))
      {
        long? count = request.MatchingPages == 0 ? null : terms.PageText is null ? entry.PageCount : 0;
        hits.Add(entry with { MatchingSheetCount = count });
        continue;
      }

      SheetSearchHit hit = entry with
      {
        SheetId = page.SheetId,
        Position = page.Position,
        Snippet = page.Snippet,
        MatchingSheets = page.MatchingSheets,
        MatchingSheetCount = page.MatchingSheetCount,
      };
      hits.Add(showsPageFacts
        ? hit with
        {
          FileName = page.FileName,
          ContentType = page.ContentType,
          UploadedAt = page.UploadedAt,
          FileTitle = page.FileTitle,
          FileAuthor = page.FileAuthor,
        }
        : hit);
    }

    return entries with { Hits = hits };
  }

  // The sheets' sort without its last tie-breaker: there is one entry per bundle. A bundle with several uploads sorts by its
  // newest (descending) or oldest (ascending), OpenSearch's default for a field with several values.
  private static JsonArray BuildSort(SheetSearchRequest request)
  {
    JsonArray sort = OpenSearchSearchService.BuildSort(request.Sort, !string.IsNullOrWhiteSpace(request.Query));
    sort.RemoveAt(sort.Count - 1);
    return sort;
  }

  private static JsonObject TogetherClause(IReadOnlyList<string> words) => new()
  {
    ["constant_score"] = new JsonObject
    {
      ["filter"] = new JsonObject
      {
        ["match_phrase"] = new JsonObject
        {
          [OpenSearchFields.BundleTextField] = new JsonObject { ["query"] = string.Join(' ', words), ["slop"] = TogetherSlop },
        },
      },
      ["boost"] = TogetherBonus,
    },
  };
}