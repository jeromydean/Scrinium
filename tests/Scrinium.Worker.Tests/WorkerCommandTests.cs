namespace Scrinium.Worker.Tests;

public class WorkerCommandTests
{
  [Fact]
  public void Parse_NoArgs_Runs()
  {
    WorkerCommand command = WorkerCommand.Parse([]);

    Assert.Equal(WorkerCommandKind.Run, command.Kind);
    Assert.Empty(command.HostArgs);
    Assert.Null(command.ErrorMessage);
  }

  [Fact]
  public void Parse_HostOptionsOnly_RunsAndPassesThemToTheHost()
  {
    WorkerCommand command = WorkerCommand.Parse(["--environment", "Development"]);

    Assert.Equal(WorkerCommandKind.Run, command.Kind);
    Assert.Equal(["--environment", "Development"], command.HostArgs);
  }

  [Fact]
  public void Parse_RebuildSearchIndex_RebuildsAndPassesTheRestToTheHost()
  {
    WorkerCommand command = WorkerCommand.Parse(["rebuild-search-index", "--environment", "Development"]);

    Assert.Equal(WorkerCommandKind.RebuildSearchIndex, command.Kind);
    Assert.Equal(["--environment", "Development"], command.HostArgs);
    Assert.Null(command.ErrorMessage);
  }

  [Theory]
  [InlineData("rebuild")]
  [InlineData("Rebuild-Search-Index")]
  [InlineData("help")]
  public void Parse_UnknownCommand_IsInvalidWithUsage(string argument)
  {
    WorkerCommand command = WorkerCommand.Parse([argument]);

    Assert.Equal(WorkerCommandKind.Invalid, command.Kind);
    Assert.NotNull(command.ErrorMessage);
    Assert.Contains(argument, command.ErrorMessage, StringComparison.Ordinal);
    Assert.Contains(WorkerCommand.Usage, command.ErrorMessage, StringComparison.Ordinal);
  }

  [Fact]
  public void Parse_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => WorkerCommand.Parse(null!)); // null! tests the guard.
  }
}