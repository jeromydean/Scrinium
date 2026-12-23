using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Net.Http.Headers;
using Scrinium.API.Metadata;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>What the tag and document type endpoints share (POC-5): the list's ETag, problem details and creator names.</summary>
public static class ListEndpointSupport
{
  /// <summary>The 409 detail for a name another entry has (archived ones included).</summary>
  public const string DuplicateNameDetail = "Another entry already has this name (archived ones count too).";

  /// <summary>The 404 detail for an unknown entry.</summary>
  public const string NotFoundDetail = "No entry has this id.";

  private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

  /// <summary>Returns the 409 detail for a delete refused while <paramref name="documents"/> documents use the entry.</summary>
  public static string InUseDetail(int documents) =>
    string.Format(CultureInfo.InvariantCulture, documents == 1 ? "Used by {0} document; archive it instead." : "Used by {0} documents; archive it instead.", documents);

  /// <summary>
  /// Answers a list read: <c>304</c> when the request's <c>If-None-Match</c> holds the list's ETag (a hash of its
  /// content, so any change, a delete included, makes a new one), else <c>200</c> with the list and the ETag.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static IResult Cached<T>(HttpContext context, IReadOnlyList<T> items)
  {
    ArgumentNullException.ThrowIfNull(context);
    ArgumentNullException.ThrowIfNull(items);
    byte[] hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(items, SerializerOptions));
    EntityTagHeaderValue etag = new(QuotedHex(hash.AsSpan(0, 16)));
    context.Response.Headers.ETag = etag.ToString();
    context.Response.Headers.CacheControl = "no-cache";
    IList<EntityTagHeaderValue> wanted = context.Request.GetTypedHeaders().IfNoneMatch;
    return wanted.Any(w => w.Equals(EntityTagHeaderValue.Any) || w.Compare(etag, useStrongComparison: false))
      ? Results.StatusCode(StatusCodes.Status304NotModified)
      : Results.Ok(items);
  }

  /// <summary>Returns the display names of the entries' creators by principal id.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static async Task<IReadOnlyDictionary<Identity, string>> CreatorNamesAsync(IEnumerable<IListDefinition> entries, IPrincipalRepository principals, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(entries);
    ArgumentNullException.ThrowIfNull(principals);
    List<Identity> ids = entries.Select(e => e.CreatedBy).Distinct().ToList();
    IReadOnlyList<Principal> found = await principals.GetByIdsAsync(ids, ct);
    return found.ToDictionary(p => p.Id, p => p.DisplayName);
  }

  /// <summary>An endpoint filter that drops <see cref="ListNameCache"/>'s copy after any request that isn't a read.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static async ValueTask<object?> InvalidateNamesAfterWritesAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
  {
    ArgumentNullException.ThrowIfNull(context);
    ArgumentNullException.ThrowIfNull(next);
    object? result = await next(context);
    if (!HttpMethods.IsGet(context.HttpContext.Request.Method))
    {
      context.HttpContext.RequestServices.GetRequiredService<ListNameCache>().Invalidate();
    }

    return result;
  }

  /// <summary>The problem for a failed save.</summary>
  public static IResult Problem(ListSaveStatus status) => status switch
  {
    ListSaveStatus.NotFound => Results.Problem(NotFoundDetail, statusCode: StatusCodes.Status404NotFound),
    ListSaveStatus.DuplicateName => Results.Problem(DuplicateNameDetail, statusCode: StatusCodes.Status409Conflict),
    _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Not a failure with a fixed problem."),
  };

  /// <summary>A 400 with <paramref name="detail"/>.</summary>
  public static IResult BadRequest(string detail) => Results.Problem(detail, statusCode: StatusCodes.Status400BadRequest);

  private static string QuotedHex(ReadOnlySpan<byte> bytes) => '"' + Convert.ToHexStringLower(bytes) + '"';
}