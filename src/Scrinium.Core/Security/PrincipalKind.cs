namespace Scrinium.Core.Security;

/// <summary>What a <see cref="Models.Principal"/> stands for.</summary>
public enum PrincipalKind
{
  /// <summary>A person signed in through a configured identity provider.</summary>
  User = 1,

  /// <summary>A provider group, known by its id (never its name).</summary>
  Group = 2,

  /// <summary>A Scrinium role (a named set of permissions), never placed on an ACL.</summary>
  Role = 3,

  /// <summary>A machine: a client-credentials client of a provider, or a Scrinium process (system work).</summary>
  Service = 4,
}