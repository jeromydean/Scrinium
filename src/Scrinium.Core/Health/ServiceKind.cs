namespace Scrinium.Core.Health;

/// <summary>Which of Scrinium's processes wrote a heartbeat (ADMIN-1).</summary>
public enum ServiceKind
{
  /// <summary>The API (<c>Scrinium.API</c>).</summary>
  Api = 0,

  /// <summary>The Worker (<c>Scrinium.Worker</c>): the outbox, the search index and its rebuilds.</summary>
  Worker = 1,

  /// <summary>The processing worker (<c>Scrinium.Processing</c>): uploads into sheets.</summary>
  Processing = 2,
}