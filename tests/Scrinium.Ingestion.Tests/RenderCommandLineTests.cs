namespace Scrinium.Ingestion.Tests;

public class RenderCommandLineTests
{
  [Theory]
  [InlineData(@"C:\app\Scrinium.Processing.exe")]
  [InlineData("/app/Scrinium.Processing")]
  public void Resolve_OwnExecutable_RunsItWithoutLeadingArguments(string processPath)
  {
    RenderCommandLine line = RenderCommandLine.Resolve(processPath, "/app/Scrinium.Processing.dll");

    Assert.Equal(processPath, line.FileName);
    Assert.Empty(line.LeadingArguments);
  }

  [Theory]
  [InlineData(@"C:\Program Files\dotnet\dotnet.exe")]
  [InlineData("/usr/share/dotnet/dotnet")]
  [InlineData("/usr/bin/DOTNET")]
  public void Resolve_DotnetHost_PutsTheAssemblyFirst(string processPath)
  {
    RenderCommandLine line = RenderCommandLine.Resolve(processPath, "/app/Scrinium.Processing.dll");

    Assert.Equal(processPath, line.FileName);
    Assert.Equal(["/app/Scrinium.Processing.dll"], line.LeadingArguments);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  public void Resolve_DotnetHostWithoutAssembly_ThrowsInvalidOperation(string? assembly)
  {
    Assert.Throws<InvalidOperationException>(() => RenderCommandLine.Resolve("/usr/bin/dotnet", assembly));
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public void Resolve_BlankProcessPath_ThrowsArgumentException(string processPath)
  {
    Assert.Throws<ArgumentException>(() => RenderCommandLine.Resolve(processPath, null));
  }
}