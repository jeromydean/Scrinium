namespace Scrinium.Processing.Tests;

public class ProcessingCommandTests
{
  [Fact]
  public void Parse_NoArgs_Runs()
  {
    ProcessingCommand command = ProcessingCommand.Parse([]);

    Assert.Equal(ProcessingCommandKind.Run, command.Kind);
    Assert.Empty(command.HostArgs);
    Assert.Null(command.ErrorMessage);
  }

  [Fact]
  public void Parse_HostOptionsOnly_RunsAndPassesThemToTheHost()
  {
    ProcessingCommand command = ProcessingCommand.Parse(["--environment", "Development"]);

    Assert.Equal(ProcessingCommandKind.Run, command.Kind);
    Assert.Equal(["--environment", "Development"], command.HostArgs);
  }

  [Fact]
  public void Parse_Render_TakesTheRequestAndOutputPaths()
  {
    ProcessingCommand command = ProcessingCommand.Parse(["render", "/work/request.json", "/work/out"]);

    Assert.Equal(ProcessingCommandKind.Render, command.Kind);
    Assert.Equal(("/work/request.json", "/work/out"), (command.RequestPath, command.OutputDirectory));
    Assert.Empty(command.HostArgs);
    Assert.Null(command.ErrorMessage);
  }

  public static TheoryData<string[]> WrongRenderArguments { get; } = new()
  {
    new[] { "render" },
    new[] { "render", "/work/request.json" },
    new[] { "render", "/work/request.json", "/work/out", "extra" },
    new[] { "render", " ", "/work/out" },
  };

  [Theory]
  [MemberData(nameof(WrongRenderArguments))]
  public void Parse_RenderWithWrongArguments_IsInvalidWithUsage(string[] args)
  {
    ProcessingCommand command = ProcessingCommand.Parse(args);

    Assert.Equal(ProcessingCommandKind.Invalid, command.Kind);
    Assert.Contains("render needs exactly two arguments", command.ErrorMessage, StringComparison.Ordinal);
    Assert.Contains(ProcessingCommand.Usage, command.ErrorMessage, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("Render")]
  [InlineData("help")]
  public void Parse_UnknownCommand_IsInvalidWithUsage(string argument)
  {
    ProcessingCommand command = ProcessingCommand.Parse([argument]);

    Assert.Equal(ProcessingCommandKind.Invalid, command.Kind);
    Assert.Contains(argument, command.ErrorMessage, StringComparison.Ordinal);
    Assert.Contains(ProcessingCommand.Usage, command.ErrorMessage, StringComparison.Ordinal);
  }

  [Fact]
  public void Parse_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => ProcessingCommand.Parse(null!)); // null! tests the guard.
  }
}