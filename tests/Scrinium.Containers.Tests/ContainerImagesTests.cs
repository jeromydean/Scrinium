namespace Scrinium.Containers.Tests;

// Ordinary tests: they run in every dotnet test, without containers.
public sealed class ContainerImagesTests
{
  [Fact]
  public void Tags_MatchDockerCompose()
  {
    string yaml = File.ReadAllText(RepositoryRoot.ComposeFilePath());

    IReadOnlyDictionary<string, string> images = ComposeImages.Parse(yaml);

    Assert.Equal(ContainerImages.Postgres, images["postgres"]);
    Assert.Equal(ContainerImages.Solr, images["solr"]);
    Assert.Equal(ContainerImages.OpenSearch, images["opensearch"]);
    Assert.Equal(ContainerImages.SeaweedFs, images["seaweedfs"]);
    Assert.Equal(ContainerImages.Gotenberg, images["gotenberg"]);
    Assert.Equal(ContainerImages.Tika, images["tika"]);
  }

  [Fact]
  public void Parse_ServicesWithAndWithoutImages_ReturnsEachServicesImage()
  {
    string yaml = """
      name: demo

      services:
        db:
          image: postgres:1
          environment:
            image: not-a-service-image
        built:
          build: .
        # a comment
        cache:
          image: "redis:2"

      volumes:
        data:
          image: ignored
      """;

    IReadOnlyDictionary<string, string> images = ComposeImages.Parse(yaml);

    Assert.Equal(2, images.Count);
    Assert.Equal("postgres:1", images["db"]);
    Assert.Equal("redis:2", images["cache"]);
  }

  [Fact]
  public void Parse_NoServices_ReturnsEmpty()
  {
    Assert.Empty(ComposeImages.Parse("volumes:\n  data:\n"));
  }

  [Fact]
  public void Parse_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => ComposeImages.Parse(null!)); // Null is the case under test.
  }
}