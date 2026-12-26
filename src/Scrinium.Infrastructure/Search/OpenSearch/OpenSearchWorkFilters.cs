using System.Text.Json.Nodes;
using Scrinium.Core.Models;
using Scrinium.Core.Search;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// The clauses of the status, assignee and date filters (WORK-1), shared by the search's filters and the facets' counts. The
/// dates are plain days, so no clause has a time zone; the caller's zone only decided what "today" is.
/// </summary>
internal static class OpenSearchWorkFilters
{
  /// <summary>
  /// Any of the ids, or (with <paramref name="includeMissing"/>) no value at all. <paramref name="ids"/> <c>null</c> means no ids
  /// were asked for; an empty list means they stand for nothing (a category without statuses), which matches no document.
  /// </summary>
  public static JsonObject? AnyOf(string field, IReadOnlyCollection<Guid>? ids, bool includeMissing)
  {
    if (ids is null)
    {
      return includeMissing ? Missing(field) : null;
    }

    JsonArray values = new();
    foreach (Guid id in ids.Distinct())
    {
      values.Add(id.ToString());
    }

    JsonObject terms = new() { ["terms"] = new JsonObject { [field] = values } };
    return includeMissing
      ? new JsonObject { ["bool"] = new JsonObject { ["should"] = new JsonArray(terms, Missing(field)), ["minimum_should_match"] = 1 } }
      : terms;
  }

  /// <summary>The status filter: the ids and the statuses of the categories.</summary>
  /// <exception cref="ArgumentException">Categories are given without <paramref name="work"/>.</exception>
  public static JsonObject? Status(SheetSearchFilters filters, SearchWorkContext? work)
  {
    if (filters.StatusCategories.Count == 0)
    {
      return AnyOf(OpenSearchFields.StatusField, filters.StatusIds.Count == 0 ? null : filters.StatusIds, filters.IncludeNoStatus);
    }

    return AnyOf(OpenSearchFields.StatusField, [.. filters.StatusIds, .. Required(work).IdsIn(filters.StatusCategories)], filters.IncludeNoStatus);
  }

  /// <summary>The filter on a day field: its named choice or its range; <c>null</c> when it filters nothing.</summary>
  /// <exception cref="ArgumentException">A named choice needs <paramref name="work"/> and it is missing.</exception>
  public static JsonObject? Day(string field, DayFilter filter, SearchWorkContext? work) =>
    filter.Choice is { } choice
      ? Choice(field, choice, work)
      : OpenSearchSearchService.DayRange(field, filter.From, filter.To, null);

  /// <summary>
  /// A named choice of a day field. The due date's choices ask what must be done, so they leave out closed documents; the
  /// other dates' don't, nor does "none".
  /// </summary>
  /// <exception cref="ArgumentException">The choice needs <paramref name="work"/> and it is missing.</exception>
  public static JsonObject Choice(string field, DayChoice choice, SearchWorkContext? work)
  {
    if (choice == DayChoice.None)
    {
      return Missing(field);
    }

    SearchWorkContext context = Required(work);
    (DateOnly? from, DateOnly? to) = DayChoices.DaysOf(choice, context.Today);
    JsonObject range = OpenSearchSearchService.DayRange(field, from, to, null) ?? throw new ArgumentOutOfRangeException(nameof(choice), choice, "The choice has no days.");
    if (field != OpenSearchFields.DueDateField || AnyOf(OpenSearchFields.StatusField, context.ClosedStatusIds, false) is not { } closed)
    {
      return range;
    }

    return new JsonObject { ["bool"] = new JsonObject { ["filter"] = new JsonArray(range), ["must_not"] = new JsonArray(closed) } };
  }

  /// <summary>Documents without a value in <paramref name="field"/>.</summary>
  public static JsonObject Missing(string field) =>
    new() { ["bool"] = new JsonObject { ["must_not"] = new JsonArray(new JsonObject { ["exists"] = new JsonObject { ["field"] = field } }) } };

  private static SearchWorkContext Required(SearchWorkContext? work) =>
    work ?? throw new ArgumentException("This filter needs the caller's day and the status categories.", nameof(work));
}