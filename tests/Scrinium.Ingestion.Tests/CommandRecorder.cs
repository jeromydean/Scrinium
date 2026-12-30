using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Scrinium.Ingestion.Tests;

/// <summary>Keeps the text of every command a context runs, so a test can count its queries.</summary>
public sealed class CommandRecorder : DbCommandInterceptor
{
  /// <summary>The commands' texts in the order they ran.</summary>
  public List<string> Commands { get; } = [];

  public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
  {
    Commands.Add(command.CommandText);
    return result;
  }

  public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
  {
    Commands.Add(command.CommandText);
    return ValueTask.FromResult(result);
  }

  public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
  {
    Commands.Add(command.CommandText);
    return result;
  }

  public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
  {
    Commands.Add(command.CommandText);
    return ValueTask.FromResult(result);
  }

  public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
  {
    Commands.Add(command.CommandText);
    return result;
  }

  public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
  {
    Commands.Add(command.CommandText);
    return ValueTask.FromResult(result);
  }
}