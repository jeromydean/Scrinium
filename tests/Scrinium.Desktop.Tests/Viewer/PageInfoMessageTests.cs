using Scrinium.Client.Viewing;
using Scrinium.Desktop.Viewer;

namespace Scrinium.Desktop.Tests.Viewer;

public class PageInfoMessageTests
{
  [Fact]
  public void TryParse_WellFormedMessage_ReadsTheSequenceAndInfo()
  {
    bool ok = PageInfoMessage.TryParse("""info:{"seq":3,"percent":87,"hasText":true,"isOcr":true,"marks":2}""", out int sequence, out PageInfo info);

    Assert.True(ok);
    Assert.Equal(3, sequence);
    Assert.Equal(new PageInfo(87, true, true, 2), info);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("rendered")]
  [InlineData("info:")]
  [InlineData("info:not json")]
  [InlineData("info:[1,2]")]
  [InlineData("""info:{"seq":3,"percent":87,"hasText":true,"isOcr":true}""")]
  [InlineData("""info:{"seq":"3","percent":87,"hasText":true,"isOcr":true,"marks":2}""")]
  [InlineData("""info:{"seq":3,"percent":87,"hasText":1,"isOcr":true,"marks":2}""")]
  [InlineData("""info:{"seq":3,"percent":0,"hasText":true,"isOcr":true,"marks":2}""")]
  [InlineData("""info:{"seq":3,"percent":87,"hasText":true,"isOcr":true,"marks":-1}""")]
  [InlineData("""key:{"seq":3,"percent":87,"hasText":true,"isOcr":true,"marks":2}""")]
  public void TryParse_AnythingElse_IsRefused(string? body)
  {
    bool ok = PageInfoMessage.TryParse(body, out int sequence, out _);

    Assert.False(ok);
    Assert.Equal(0, sequence);
  }
}