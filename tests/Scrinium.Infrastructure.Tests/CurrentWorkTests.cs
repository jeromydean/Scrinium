using Scrinium.Infrastructure.Health;

namespace Scrinium.Infrastructure.Tests;

public sealed class CurrentWorkTests
{
  [Fact]
  public void Describe_Idle_IsNull()
  {
    Assert.Null(new CurrentWork().Describe());
  }

  [Fact]
  public void Describe_JobsRunning_CountsThemUntilDisposed()
  {
    CurrentWork work = new();
    IDisposable first = work.BeginJob();
    using (work.BeginJob())
    {
      Assert.Equal("2 jobs", work.Describe());
    }

    Assert.Equal("1 job", work.Describe());
    first.Dispose();
    first.Dispose();
    Assert.Null(work.Describe());
  }

  [Fact]
  public void Describe_ActivityAndJobs_JoinsBoth()
  {
    CurrentWork work = new();
    work.SetActivity("Rebuilding the search index");
    using (work.BeginJob())
    {
      Assert.Equal("Rebuilding the search index; 1 job", work.Describe());
    }

    work.SetActivity(null);
    Assert.Null(work.Describe());
  }
}