using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Tests;

/// <summary>Fixed, obviously synthetic principal ids for tests (SEC-3: uploaders and ACL tokens are principal GUIDs).</summary>
public static class TestPrincipals
{
  /// <summary>A synthetic user.</summary>
  public static readonly Identity Alice = Identity.FromGuid(new Guid("a11ce000-0000-4000-8000-000000000001"));

  /// <summary>Another synthetic user.</summary>
  public static readonly Identity Bob = Identity.FromGuid(new Guid("b0b00000-0000-4000-8000-000000000002"));

  /// <summary>A third synthetic user, for "someone else".</summary>
  public static readonly Identity Carol = Identity.FromGuid(new Guid("ca401000-0000-4000-8000-000000000003"));

  /// <summary>A synthetic group.</summary>
  public static readonly Identity Staff = Identity.FromGuid(new Guid("57aff000-0000-4000-8000-000000000004"));

  /// <summary>Alice's user token.</summary>
  public static string AliceToken => PrincipalTokens.ForUser(Alice);

  /// <summary>Bob's user token.</summary>
  public static string BobToken => PrincipalTokens.ForUser(Bob);

  /// <summary>Carol's user token.</summary>
  public static string CarolToken => PrincipalTokens.ForUser(Carol);

  /// <summary>The group's token.</summary>
  public static string StaffToken => PrincipalTokens.ForGroup(Staff);
}