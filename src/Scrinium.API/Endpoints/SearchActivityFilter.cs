using Scrinium.Core.Search;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Times a search endpoint and records it in <see cref="SearchActivity"/> (ADMIN-4): 2xx is a success, 5xx or an
/// exception a failure. A 4xx answer isn't a search, and a request the client cancelled says nothing about the
/// server, so neither is recorded.
/// </summary>
/// <param name="kind">What the endpoint is for.</param>
public sealed class SearchActivityFilter(SearchCallKind kind) : IEndpointFilter
{
  /// <inheritdoc />
  public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
  {
    ArgumentNullException.ThrowIfNull(context);
    ArgumentNullException.ThrowIfNull(next);
    HttpContext http = context.HttpContext;
    SearchActivity activity = http.RequestServices.GetRequiredService<SearchActivity>();
    TimeProvider timeProvider = http.RequestServices.GetRequiredService<TimeProvider>();
    long started = timeProvider.GetTimestamp();
    object? result;
    try
    {
      result = await next(context);
    }
    catch (Exception) when (!http.RequestAborted.IsCancellationRequested)
    {
      activity.RecordRequest(kind, SearchOutcome.Failed, timeProvider.GetElapsedTime(started));
      throw;
    }

    TimeSpan elapsed = timeProvider.GetElapsedTime(started);
    if (!http.RequestAborted.IsCancellationRequested && OutcomeOf(result) is { } outcome)
    {
      activity.RecordRequest(kind, outcome, elapsed);
    }

    return result;
  }

  private static SearchOutcome? OutcomeOf(object? result) =>
    ((result as IStatusCodeHttpResult)?.StatusCode ?? StatusCodes.Status200OK) switch
    {
      >= 200 and < 300 => SearchOutcome.Succeeded,
      >= 500 => SearchOutcome.Failed,
      _ => null,
    };
}