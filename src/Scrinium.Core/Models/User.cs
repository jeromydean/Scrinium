using System;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

public class User
{
  public Identity Id { get; private set; }
  public string Username { get; private set; }
  public string? Email { get; private set; }

  protected User() { }

  public User(Identity id, string username, string? email = null)
  {
    Id = id;
    Username = username;
    Email = email;
  }
}