using Scrinium.Infrastructure.Http;

namespace Scrinium.Infrastructure.Tests;

public class BaseAddressTests
{
  [Theory]
  [InlineData("http://localhost:9200/scrinium", "http://localhost:9200/scrinium/")]
  [InlineData("http://localhost:9200/scrinium/", "http://localhost:9200/scrinium/")]
  [InlineData("http://localhost:8888", "http://localhost:8888/")]
  public void Create_Url_EndsWithSlashAndKeepsPath(string url, string expected)
  {
    Uri baseAddress = BaseAddress.Create(url);

    Assert.Equal(expected, baseAddress.ToString());
    Assert.Equal("http://localhost:9200/scrinium/_search", new Uri(BaseAddress.Create("http://localhost:9200/scrinium"), "_search").ToString());
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  [InlineData("relative/path")]
  public void Create_InvalidUrl_ThrowsArgumentException(string url)
  {
    Assert.ThrowsAny<ArgumentException>(() => BaseAddress.Create(url));
  }
}