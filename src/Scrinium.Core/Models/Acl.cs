using System;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

public class Acl
{
  public Identity Id { get; private set; }
  public Identity ResourceId { get; private set; }
  public string PrincipalToken { get; private set; }

  protected Acl() { }

  public Acl(Identity id, Identity resourceId, string principalToken)
  {
    Id = id;
    ResourceId = resourceId;
    PrincipalToken = principalToken;
  }
}