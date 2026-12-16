using Scrinium.Infrastructure.Http;

namespace Scrinium.Infrastructure.Tests;

public class BaseAddressTests
{
  [Theory]
  [InlineData("http://localhost:8983/solr/scrinium", "http://localhost:8983/solr/scrinium/")]
  [InlineData("http://localhost:8983/solr/scrinium/", "http://localhost:8983/solr/scrinium/")]
  [InlineData("http://localhost:8888", "http://localhost:8888/")]
  public void Create_Url_EndsWithSlashAndKeepsPath(string url, string expected)
  {
    Uri baseAddress = BaseAddress.Create(url);

    Assert.Equal(expected, baseAddress.ToString());
    Assert.Equal("http://localhost:8983/solr/scrinium/select", new Uri(BaseAddress.Create("http://localhost:8983/solr/scrinium"), "select").ToString());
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