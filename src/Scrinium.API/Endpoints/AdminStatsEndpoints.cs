using Scrinium.API.Authentication;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Security;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps the System status page's charts by day (ADMIN-1): <c>GET /api/admin/stats/uploads?days=14&amp;tz=</c> and
/// <c>GET /api/admin/stats/stage-times?days=7&amp;tz=</c>. <c>tz</c> is the admin's IANA time zone (UTC when left
/// out), so the days are the admin's days. Needs <c>system.health</c>.
/// </summary>
public static class AdminStatsEndpoints
{
  /// <summary>The days the uploads chart shows unless asked otherwise.</summary>
  public const int DefaultUploadDays = 14;

  /// <summary>The days the stage times cover unless asked otherwise.</summary>
  public const int DefaultStageDays = 7;

  /// <summary>The answer when <c>tz</c> isn't a time zone.</summary>
  public const string BadTimeZoneDetail = "tz must be an IANA time zone, such as Europe/Berlin.";

  /// <summary>The answer when <c>days</c> is out of range.</summary>
  public static readonly string BadDaysDetail = $"days must be from 1 to {StatsPeriod.MaxDays}.";

  /// <summary>Maps the endpoints.</summary>
  public static void MapAdminStatsEndpoints(this IEndpointRouteBuilder app)
  {
    RouteGroupBuilder group = app.MapGroup("/api/admin/stats").RequirePermission(Permissions.SystemHealth);
    group.MapGet("/uploads", GetUploadsAsync);
    group.MapGet("/stage-times", GetStageTimesAsync);
  }

  /// <summary>The time zone named <paramref name="tz"/> (UTC when blank), or <c>null</c> when there is none with an IANA id.</summary>
  public static TimeZoneInfo? ZoneOf(string? tz)
  {
    if (string.IsNullOrWhiteSpace(tz))
    {
      return TimeZoneInfo.Utc;
    }

    if (!TimeZoneInfo.TryFindSystemTimeZoneById(tz, out TimeZoneInfo? zone))
    {
      return null;
    }

    return zone.HasIanaId || TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out _) ? zone : null;
  }

  private static async Task<IResult> GetUploadsAsync(HttpContext context, IUploadStatsReader stats, TimeProvider timeProvider, int? days, string? tz)
  {
    if (!TryPeriod(timeProvider, days ?? DefaultUploadDays, tz, out StatsPeriod? period, out IResult problem))
    {
      return problem;
    }

    IReadOnlyList<UploadDay> rows = await stats.GetUploadsPerDayAsync(period, context.RequestAborted);
    return Results.Ok(new UploadStatsResponse(period.FirstDay, period.LastDay, rows.Select(UploadDayResponse.From).ToList()));
  }

  private static async Task<IResult> GetStageTimesAsync(HttpContext context, IUploadStatsReader stats, TimeProvider timeProvider, int? days, string? tz)
  {
    if (!TryPeriod(timeProvider, days ?? DefaultStageDays, tz, out StatsPeriod? period, out IResult problem))
    {
      return problem;
    }

    IReadOnlyList<StageTime> rows = await stats.GetStageTimesAsync(period, context.RequestAborted);
    return Results.Ok(new StageTimesResponse(period.FirstDay, period.LastDay, rows.Select(StageTimeResponse.From).ToList()));
  }

  // problem is the 400 to answer when it returns false.
  private static bool TryPeriod(
    TimeProvider timeProvider,
    int days,
    string? tz,
    [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out StatsPeriod? period,
    out IResult problem)
  {
    period = null;
    problem = Results.Empty;
    if (days is < 1 or > StatsPeriod.MaxDays)
    {
      problem = Results.Problem(BadDaysDetail, statusCode: StatusCodes.Status400BadRequest);
      return false;
    }

    if (ZoneOf(tz) is not { } zone)
    {
      problem = Results.Problem(BadTimeZoneDetail, statusCode: StatusCodes.Status400BadRequest);
      return false;
    }

    period = StatsPeriod.EndingToday(timeProvider.GetUtcNow(), days, zone);
    return true;
  }
}