using System;
using System.Collections.Generic;
using System.Linq;

using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

public class Bundle
{
  /// <summary>The maximum length of <see cref="Name"/> (matches the database column).</summary>
  public const int MaxNameLength = 255;

  public IEnumerable<string> AllowedAccessTokens { get; private set; } = Enumerable.Empty<string>();
  public Identity Id { get; private set; } = default!;
  public string Name { get; private set; } = string.Empty;
  public DateTime CreatedAt { get; private set; }
  public DateTime UpdatedAt { get; private set; }

  private readonly List<Sheet> _sheets = new();
  public IReadOnlyCollection<Sheet> Sheets => _sheets.AsReadOnly();

  protected Bundle() { }

  public Bundle(Identity id, string name)
  {
    Id = id;
    Name = name;
    CreatedAt = DateTime.UtcNow;
    UpdatedAt = DateTime.UtcNow;
  }

  public void AddSheet(Sheet sheet)
  {
    if (sheet.BundleId != Id)
    {
      throw new ArgumentException("Sheet must belong to this Bundle.");
    }
    _sheets.Add(sheet);
  }

  public void SetAllowedAccessTokens(IEnumerable<string> tokens) => AllowedAccessTokens = tokens;
}