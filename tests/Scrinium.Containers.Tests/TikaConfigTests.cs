using System.Text.Json;
using Scrinium.Infrastructure.Http;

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

  [Fact]
  public void Config_SaysItIsFullBeforeTheClientGivesUp()
  {
    // ISSUE-18: waiting for a fork and then parsing must fit into one client attempt, or a page Tika would have read times out.
    using (JsonDocument config = Load())
    {
      int wait = config.RootElement.GetProperty("pipes").GetProperty("maxWaitForClientMillis").GetInt32();
      int parse = config.RootElement.GetProperty("parse-context").GetProperty("timeout-limits").GetProperty("totalTaskTimeoutMillis").GetInt32();

      Assert.Equal(20000, wait);
      Assert.True(TimeSpan.FromMilliseconds(wait + parse) < HttpResilience.OcrAttemptTimeout);
      Assert.True(TimeSpan.FromMilliseconds(wait + parse) < HttpResilience.ExtractionAttemptTimeout);
    }
  }

  [Fact]
  public void Config_OcrPresetTurnsOcrOnForEveryPageAt300DpiInEnglishAndGerman()
  {
    // ING-3: TikaOcr calls PUT tika/preset/ocr/xml. A preset is laid over parse-context, so the task timeout and the
    // skipped attachments above still apply to it (docs/benchmarks/ING-3.md).
    using (JsonDocument config = Load())
    {
      JsonElement presets = config.RootElement.GetProperty("presets");
      JsonElement ocr = presets.GetProperty("ocr");

      Assert.Equal(["ocr"], presets.EnumerateObject().Select(p => p.Name));
      Assert.True(ocr.GetProperty("text-recognizers").GetProperty("enabled").GetBoolean());
      Assert.Equal("OCR", ocr.GetProperty("pages").GetProperty("text").GetString());
      Assert.Equal(300, ocr.GetProperty("pages").GetProperty("render").GetProperty("dpi").GetInt32());
      Assert.Equal("eng+deu", ocr.GetProperty("tesseract-ocr-parser").GetProperty("language").GetString());
      Assert.False(ocr.TryGetProperty("timeout-limits", out _), "The OCR preset keeps the server's 60 s task limit.");
    }
  }

  [Fact]
  public void Config_LeavesPerRequestConfigOff()
  {
    // Requests can only pick the preset by name; they can't send parser settings (/tika/config/* answers 403).
    using (JsonDocument config = Load())
    {
      JsonElement server = config.RootElement.GetProperty("server");

      Assert.False(server.TryGetProperty("allowPerRequestConfig", out JsonElement allowed) && allowed.GetBoolean());
    }
  }

  private static JsonDocument Load() => JsonDocument.Parse(File.ReadAllText(RepositoryRoot.TikaConfigPath()));
}