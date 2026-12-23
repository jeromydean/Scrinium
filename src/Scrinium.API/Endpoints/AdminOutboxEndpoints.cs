using Scrinium.API.Authentication;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.API.Endpoints;

/// <summary>
/// The outbox's admin API (ADMIN-1): queues and dead letters by reason (<c>system.health</c>), and retrying dead
/// letters (<c>system.maintain</c>), which writes <c>OutboxDeliveriesRetried</c> with the caller as its actor.
/// </summary>
public static class AdminOutboxEndpoints
{
  /// <summary>The page size of the dead-letter list when none is given.</summary>
  public const int DefaultLimit = 50;

  /// <summary>The largest page of the dead-letter list.</summary>
  public const int MaxLimit = 200;

  /// <summary>The answer when the retry request doesn't say what to retry.</summary>
  public const string BadRetryDetail = "Give exactly one of: deliveries (each with messageId and consumer), group, or all: true.";

  /// <summary>The answer when the cursor can't be read.</summary>
  public const string BadCursorDetail = "The cursor can't be read; start again without it.";

  /// <summary>The answer when the limit is out of range.</summary>
  public const string BadLimitDetail = "The limit must be between 1 and 200.";

  /// <summary>Maps the endpoints.</summary>
  public static void MapAdminOutboxEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/admin/outbox", GetAsync).RequirePermission(Permissions.SystemHealth);
    app.MapGet("/api/admin/outbox/dead-letters", ListDeadLettersAsync).RequirePermission(Permissions.SystemHealth);
    app.MapPost("/api/admin/outbox/dead-letters/retry", RetryAsync).RequirePermission(Permissions.SystemMaintain);
  }

  /// <summary>The selection a retry request asks for, or <c>null</c> when it doesn't ask for exactly one kind.</summary>
  public static DeadLetterSelection? SelectionOf(DeadLetterRetryRequest? request)
  {
    if (request is null)
    {
      return null;
    }

    string? group = string.IsNullOrWhiteSpace(request.Group) ? null : request.Group.Trim();
    IReadOnlyList<DeadLetterKeyRequest> deliveries = request.Deliveries ?? [];
    bool all = request.All == true;
    if ((deliveries.Count > 0 ? 1 : 0) + (group is null ? 0 : 1) + (all ? 1 : 0) != 1)
    {
      return null;
    }

    if (all)
    {
      return DeadLetterSelection.All;
    }

    if (group is not null)
    {
      return DeadLetterSelection.InGroup(group);
    }

    List<DeadLetterKey> keys = [];
    foreach (DeadLetterKeyRequest delivery in deliveries)
    {
      if (delivery.MessageId == Guid.Empty || string.IsNullOrWhiteSpace(delivery.Consumer))
      {
        return null;
      }

      keys.Add(new DeadLetterKey(new Identity(delivery.MessageId), delivery.Consumer.Trim()));
    }

    return DeadLetterSelection.Of(keys);
  }

  private static async Task<IResult> GetAsync(HttpContext context, IOutboxAdminRepository outbox, TimeProvider timeProvider)
  {
    CancellationToken ct = context.RequestAborted;
    IReadOnlyList<OutboxConsumerStatus> consumers = await outbox.GetConsumersAsync(OutboxSubscriptions.Default.Consumers, timeProvider.GetUtcNow().UtcDateTime.AddHours(-1), ct);
    IReadOnlyList<DeadLetterGroup> groups = ErrorGroups.GroupDeadLetters(await outbox.ListDeadLettersAsync(ct));
    return Results.Ok(new OutboxResponse(consumers.Select(OutboxConsumerResponse.From).ToList(), groups.Select(DeadLetterGroupResponse.From).ToList()));
  }

  private static async Task<IResult> ListDeadLettersAsync(HttpContext context, IOutboxAdminRepository outbox, string? group, string? cursor, int? limit)
  {
    int pageSize = limit ?? DefaultLimit;
    if (pageSize is < 1 or > MaxLimit)
    {
      return Results.Problem(BadLimitDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    DeadLetterCursor? after = null;
    if (cursor is not null && !DeadLetterCursor.TryDecode(cursor, out after))
    {
      return Results.Problem(BadCursorDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    IEnumerable<DeadLetter> letters = await outbox.ListDeadLettersAsync(context.RequestAborted);
    if (!string.IsNullOrWhiteSpace(group))
    {
      string key = group.Trim();
      letters = letters.Where(d => string.Equals(ErrorGroups.KeyOf(d.Error), key, StringComparison.Ordinal));
    }

    List<DeadLetter> page = letters
      .OrderBy(d => d.CreatedAt)
      .ThenBy(d => d.MessageId.Value)
      .ThenBy(d => d.Consumer, StringComparer.Ordinal)
      .Where(d => after is null || after.IsBefore(d))
      .Take(pageSize + 1)
      .ToList();
    string? next = null;
    if (page.Count > pageSize)
    {
      page.RemoveAt(page.Count - 1);
      next = DeadLetterCursor.After(page[^1]).Encode();
    }

    return Results.Ok(new DeadLetterListResponse(page.Select(DeadLetterResponse.From).ToList(), next));
  }

  private static async Task<IResult> RetryAsync(HttpContext context, DeadLetterRetryRequest? request, DeadLetterRetryService retries)
  {
    DeadLetterSelection? selection = SelectionOf(request);
    if (selection is null)
    {
      return Results.Problem(BadRetryDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    return Results.Ok(new DeadLetterRetryResponse(await retries.RetryAsync(selection, context.RequestAborted)));
  }
}