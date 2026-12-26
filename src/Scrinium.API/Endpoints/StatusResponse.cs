using Scrinium.Core.Metadata;
using Scrinium.Core.Models;

namespace Scrinium.API.Endpoints;

/// <summary>A status as <c>GET /api/statuses</c> returns it (WORK-1).</summary>
/// <param name="Id">The status's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Description">Its description, or <c>null</c>.</param>
/// <param name="Category"><c>new</c>, <c>in_progress</c>, <c>done</c> or <c>canceled</c>.</param>
/// <param name="Archived"><c>true</c> when archived: kept on documents and in filters, gone from pickers.</param>
public sealed record StatusResponse(Guid Id, string Name, string? Description, string Category, bool Archived)
{
  /// <summary>Builds the response.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="status"/> is null.</exception>
  public static StatusResponse From(Status status)
  {
    ArgumentNullException.ThrowIfNull(status);
    return new StatusResponse(status.Id.Value, status.Name, status.Description, StatusRules.CategoryName(status.Category), status.IsArchived);
  }
}