using System.Text.Json;

namespace Scrinium.Containers.Tests;

// Ordinary tests: they run in every dotnet test, without containers. Tika 4.x reads no per-request headers for OCR or
// attachments (OPS-6), so the server config is what keeps both off; these tests keep the file from drifting.
public sealed class TikaConfigTests
{
  [Fact]
  public void Config_OpensOnlyTheRoutesTheProcessingWorkerCalls()
  {
    using (JsonDocument config = Load())
    {
      JsonElement endpoints = config.RootElement.GetProperty("server").GetProperty("endpoints");

      Assert.Equal(["meta", "tika", "version"], endpoints.EnumerateArray().Select(e => e.GetString()));
    }
  }

  [Fact]
  public void Config_TurnsOcrOffAndSkipsEmbeddedFiles()
  {
    using (JsonDocument config = Load())
    {
      JsonElement context = config.RootElement.GetProperty("parse-context");

      Assert.False(context.GetProperty("text-recognizers").GetProperty("enabled").GetBoolean());
      Assert.Equal(JsonValueKind.Object, context.GetProperty("skip-embedded-document-selector").ValueKind);
    }
  }

  [Fact]
  public void Config_StopsAParseAfterSixtySecondsInAOneGigabyteChild()
  {
    // 60 s stays below the client's 90 s per attempt (Http:Resilience:Extraction), so Tika answers 503 first.
    using (JsonDocument config = Load())
    {
      JsonElement timeout = config.RootElement.GetProperty("parse-context").GetProperty("timeout-limits");
      JsonElement jvmArgs = config.RootElement.GetProperty("pipes").GetProperty("forkedJvmArgs");

      Assert.Equal(60000, timeout.GetProperty("totalTaskTimeoutMillis").GetInt32());
      Assert.Equal(["-Xmx1g"], jvmArgs.EnumerateArray().Select(e => e.GetString()));
    }
  }

  private static JsonDocument Load() => JsonDocument.Parse(File.ReadAllText(RepositoryRoot.TikaConfigPath()));
}