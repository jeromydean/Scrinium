using System;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

public class Tag
{
  public Identity Id { get; private set; }
  public string Label { get; private set; }
  public Identity CreatedBy { get; private set; }

  protected Tag() { }

  public Tag(Identity id, string label, Identity createdBy)
  {
    Id = id;
    Label = label;
    CreatedBy = createdBy;
  }
}
