using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class DatabaseUploadDateStoreTests
{
  [Theory]
  [InlineData("Host=localhost;Database=scrinium")]
  [InlineData("Host=127.0.0.1;Port=5432;Database=scrinium")]
  public void Constructor_LocalHost_IsAccepted(string connectionString)
  {
    Assert.NotNull(new DatabaseUploadDateStore(connectionString));
  }

  [Theory]
  [InlineData("Host=db.example.test;Database=scrinium")]
  [InlineData("Host=localhost,db.example.test;Database=scrinium")]
  [InlineData("Host=localhost.example.test;Database=scrinium")]
  [InlineData("Database=scrinium")]
  [InlineData("not a connection string")]
  [InlineData(" ")]
  public void Constructor_AnythingElse_IsRefused(string connectionString)
  {
    Assert.Throws<ArgumentException>(() => new DatabaseUploadDateStore(connectionString));
  }
}