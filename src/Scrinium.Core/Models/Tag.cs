using System;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

public class Tag
{
  public Identity Id { get; private set; } = default!;
  public string Label { get; private set; } = string.Empty;
  public Identity CreatedBy { get; private set; } = default!;

  protected Tag() { }

  public Tag(Identity id, string label, Identity createdBy)
  {
    Id = id;
    Label = label;
    CreatedBy = createdBy;
  }
}