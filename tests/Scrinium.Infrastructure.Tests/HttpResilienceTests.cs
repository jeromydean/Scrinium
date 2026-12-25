using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Polly.CircuitBreaker;
using Polly.Timeout;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Infrastructure.Tests;

public sealed class HttpResilienceTests : IDisposable
{
  private const string ClientName = "test";
  private static readonly Uri BaseAddress = new("http://service.test/");

  private readonly FakeTimeProvider _time;
  private readonly ScriptedHandler _handler;

  public HttpResilienceTests()
  {
    _time = new FakeTimeProvider();
    _handler = new ScriptedHandler(_time);
  }

  public void Dispose() => _handler.Dispose();

  [Fact]
  public async Task GetAsync_ServiceUnavailableTwiceThenOk_IsSentThreeTimes()
  {
    _handler.Answer(HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);
    HttpClient client = CreateClient(HttpResilience.SearchSection);

    using (HttpResponseMessage response = await RunWithClockAsync(client.GetAsync("select", TestContext.Current.CancellationToken)))
    {
      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    Assert.Equal(3, _handler.Attempts.Count);
  }

  [Fact]
  public async Task GetAsync_AlwaysUnavailable_GivesUpAfterThreeRetries()
  {
    _handler.Answer(HttpStatusCode.ServiceUnavailable);
    HttpClient client = CreateClient(HttpResilience.SearchSection);

    using (HttpResponseMessage response = await RunWithClockAsync(client.GetAsync("select", TestContext.Current.CancellationToken)))
    {
      Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    Assert.Equal(1 + HttpResilience.MaxRetries, _handler.Attempts.Count);
  }

  [Fact]
  public async Task GetAsync_BadRequest_IsNotRetried()
  {
    _handler.Answer(HttpStatusCode.BadRequest, HttpStatusCode.OK);
    HttpClient client = CreateClient(HttpResilience.SearchSection);

    using (HttpResponseMessage response = await RunWithClockAsync(client.GetAsync("select", TestContext.Current.CancellationToken)))
    {
      Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    Assert.Single(_handler.Attempts);
  }

  [Fact]
  public async Task SendAsync_RetryDisabled_IsSentOnceOnServiceUnavailable()
  {
    _handler.Answer(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);
    HttpClient client = CreateClient(HttpResilience.SearchSection);
    using (HttpRequestMessage request = new(HttpMethod.Post, "upload"))
    {
      HttpResilience.DisableRetry(request);

      using (HttpResponseMessage response = await RunWithClockAsync(client.SendAsync(request, TestContext.Current.CancellationToken)))
      {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
      }
    }

    Assert.Single(_handler.Attempts);
  }

  [Theory]
  [InlineData(HttpResilience.SearchSection, 10)]
  public async Task GetAsync_AttemptHangs_IsCutOffAtTheAttemptTimeout(string section, int attemptSeconds)
  {
    _handler.Hang = true;
    HttpClient client = CreateClient(section);

    await Assert.ThrowsAsync<TimeoutRejectedException>(() => RunWithClockAsync(client.GetAsync("select", TestContext.Current.CancellationToken)));

    Assert.True(_handler.Attempts.Count >= 2, "A timed-out attempt is retried.");
    Assert.Equal(TimeSpan.FromSeconds(attemptSeconds), _handler.CancelledAfter[0]);
  }

  [Fact]
  public async Task GetAsync_ConversionAttemptHangs_IsCutOffAfter150Seconds()
  {
    _handler.Hang = true;
    HttpClient client = CreateClient(HttpResilience.ConversionSection);

    await Assert.ThrowsAsync<TimeoutRejectedException>(() => RunWithClockAsync(client.GetAsync("convert", TestContext.Current.CancellationToken)));

    Assert.Equal(TimeSpan.FromSeconds(150), HttpResilience.ConversionAttemptTimeout);
    Assert.Equal(TimeSpan.FromSeconds(150), HttpResilience.ConversionTotalTimeout);
    Assert.Equal(TimeSpan.FromSeconds(150), _handler.CancelledAfter[0]);
  }

  [Fact]
  public async Task GetAsync_ConversionSectionOverridesTheAttemptTimeout_UsesTheConfiguredTimeout()
  {
    _handler.Hang = true;
    HttpClient client = CreateClient(
      HttpResilience.ConversionSection,
      new Dictionary<string, string?> { [HttpResilience.ConversionSection + ":AttemptTimeout:Timeout"] = "00:00:30" });

    await Assert.ThrowsAsync<TimeoutRejectedException>(() => RunWithClockAsync(client.GetAsync("convert", TestContext.Current.CancellationToken)));

    Assert.Equal(TimeSpan.FromSeconds(30), _handler.CancelledAfter[0]);
  }

  [Fact]
  public async Task SendAsync_ConversionRetryDisabled_IsSentOnceOnServiceUnavailable()
  {
    _handler.Answer(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);
    HttpClient client = CreateClient(HttpResilience.ConversionSection);
    using (HttpRequestMessage request = new(HttpMethod.Post, "convert"))
    {
      HttpResilience.DisableRetry(request);

      using (HttpResponseMessage response = await RunWithClockAsync(client.SendAsync(request, TestContext.Current.CancellationToken)))
      {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
      }
    }

    Assert.Single(_handler.Attempts);
  }

  [Fact]
  public async Task GetAsync_ExtractionAttemptHangs_IsCutOffAfter90Seconds()
  {
    _handler.Hang = true;
    HttpClient client = CreateClient(HttpResilience.ExtractionSection);

    await Assert.ThrowsAsync<TimeoutRejectedException>(() => RunWithClockAsync(client.GetAsync("meta", TestContext.Current.CancellationToken)));

    Assert.Equal(TimeSpan.FromSeconds(90), HttpResilience.ExtractionAttemptTimeout);
    Assert.Equal(TimeSpan.FromSeconds(90), HttpResilience.ExtractionTotalTimeout);
    Assert.Equal(TimeSpan.FromSeconds(90), _handler.CancelledAfter[0]);
  }

  [Fact]
  public async Task SendAsync_ExtractionRetryDisabledAndTikaHangs_IsSentOnceAndCutOffAfter90Seconds()
  {
    _handler.Hang = true;
    HttpClient client = CreateClient(HttpResilience.ExtractionSection);
    using (HttpRequestMessage request = new(HttpMethod.Put, "tika"))
    {
      HttpResilience.DisableRetry(request);

      await Assert.ThrowsAsync<TimeoutRejectedException>(() => RunWithClockAsync(client.SendAsync(request, TestContext.Current.CancellationToken)));
    }

    Assert.Single(_handler.Attempts);
    Assert.Equal(TimeSpan.FromSeconds(90), _handler.CancelledAfter[0]);
  }

  [Fact]
  public async Task SendAsync_OcrRetryDisabledAndTikaHangs_IsSentOnceAndCutOffAfter90Seconds()
  {
    // Tika's OCR preset stops a page after 60 s (totalTaskTimeoutMillis), so its 503 comes before this cut-off.
    _handler.Hang = true;
    HttpClient client = CreateClient(HttpResilience.OcrSection);
    using (HttpRequestMessage request = new(HttpMethod.Put, "tika/preset/ocr/xml"))
    {
      HttpResilience.DisableRetry(request);

      await Assert.ThrowsAsync<TimeoutRejectedException>(() => RunWithClockAsync(client.SendAsync(request, TestContext.Current.CancellationToken)));
    }

    Assert.Equal(TimeSpan.FromSeconds(90), HttpResilience.OcrAttemptTimeout);
    Assert.Equal(TimeSpan.FromSeconds(90), HttpResilience.OcrTotalTimeout);
    Assert.Single(_handler.Attempts);
    Assert.Equal(TimeSpan.FromSeconds(90), _handler.CancelledAfter[0]);
  }

  [Fact]
  public async Task GetAsync_ExtractionSectionOverridesTheAttemptTimeout_UsesTheConfiguredTimeout()
  {
    _handler.Hang = true;
    HttpClient client = CreateClient(
      HttpResilience.ExtractionSection,
      new Dictionary<string, string?> { [HttpResilience.ExtractionSection + ":AttemptTimeout:Timeout"] = "00:00:20" });

    await Assert.ThrowsAsync<TimeoutRejectedException>(() => RunWithClockAsync(client.GetAsync("meta", TestContext.Current.CancellationToken)));

    Assert.Equal(TimeSpan.FromSeconds(20), _handler.CancelledAfter[0]);
  }

  [Fact]
  public async Task GetAsync_SectionOverridesTheRetries_UsesTheConfiguredCount()
  {
    _handler.Answer(HttpStatusCode.ServiceUnavailable);
    HttpClient client = CreateClient(
      HttpResilience.SearchSection,
      new Dictionary<string, string?> { [HttpResilience.SearchSection + ":Retry:MaxRetryAttempts"] = "1" });

    using (HttpResponseMessage response = await RunWithClockAsync(client.GetAsync("select", TestContext.Current.CancellationToken)))
    {
      Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    Assert.Equal(2, _handler.Attempts.Count);
  }

  // Polly opens the circuit when 10% of at least 100 requests in the sampling window failed.
  [Fact]
  public async Task SendAsync_RetryDisabledAndAlwaysBusy_KeepsTheCircuitClosed()
  {
    _handler.Answer(HttpStatusCode.TooManyRequests);
    HttpClient client = CreateClient(HttpResilience.OcrSection);

    for (int i = 0; i < 150; i++)
    {
      Assert.Equal(HttpStatusCode.TooManyRequests, await SendOnceAsync(client));
    }

    Assert.Equal(150, _handler.Attempts.Count);
  }

  [Fact]
  public async Task SendAsync_RetryDisabledAndAlwaysUnavailable_OpensTheCircuit()
  {
    _handler.Answer(HttpStatusCode.ServiceUnavailable);
    HttpClient client = CreateClient(HttpResilience.OcrSection);

    await Assert.ThrowsAsync<BrokenCircuitException>(async () =>
    {
      for (int i = 0; i < 150; i++)
      {
        await SendOnceAsync(client);
      }
    });
    Assert.True(_handler.Attempts.Count < 150, "An open circuit sends nothing.");
  }

  [Fact]
  public async Task GetAsync_RetriesAllowedAndAlwaysBusy_OpensTheCircuit()
  {
    // Only a caller that waits by itself (DisableRetry) is left out; other clients keep the standard rule.
    _handler.Answer(HttpStatusCode.TooManyRequests);
    HttpClient client = CreateClient(HttpResilience.SearchSection, new Dictionary<string, string?> { [HttpResilience.SearchSection + ":CircuitBreaker:MinimumThroughput"] = "10" });

    await Assert.ThrowsAsync<BrokenCircuitException>(async () =>
    {
      for (int i = 0; i < 20; i++)
      {
        using (await RunWithClockAsync(client.GetAsync("select", TestContext.Current.CancellationToken)))
        {
        }
      }
    });
  }

  [Fact]
  public void AddScriniumResilience_SwitchesOffTheHttpClientTimeout()
  {
    HttpClient client = CreateClient(HttpResilience.SearchSection);

    Assert.Equal(Timeout.InfiniteTimeSpan, client.Timeout);
  }

  [Fact]
  public void AddScriniumResilience_BadArguments_Throw()
  {
    IConfiguration configuration = new ConfigurationBuilder().Build();
    IHttpClientBuilder builder = new ServiceCollection().AddHttpClient(ClientName);

    Assert.Throws<ArgumentNullException>(() => HttpResilience.AddScriniumResilience(null!, configuration, HttpResilience.SearchSection)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => builder.AddScriniumResilience(null!, HttpResilience.SearchSection)); // null! tests the guard.
    Assert.Throws<ArgumentException>(() => builder.AddScriniumResilience(configuration, " "));
  }

  private HttpClient CreateClient(string section, Dictionary<string, string?>? settings = null)
  {
    IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(settings ?? []).Build();
    ServiceCollection services = new();
    services.AddSingleton<TimeProvider>(_time);
    services.AddHttpClient(ClientName, c => c.BaseAddress = BaseAddress)
      .ConfigurePrimaryHttpMessageHandler(() => _handler)
      .AddScriniumResilience(configuration, section);
    return services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>().CreateClient(ClientName);
  }

  private static async Task<HttpStatusCode> SendOnceAsync(HttpClient client)
  {
    using (HttpRequestMessage request = new(HttpMethod.Put, "tika"))
    {
      HttpResilience.DisableRetry(request);
      using (HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken))
      {
        return response.StatusCode;
      }
    }
  }

  // Moves the fake clock a second at a time until the call finishes (at most 10 minutes of fake time).
  private async Task<T> RunWithClockAsync<T>(Task<T> call)
  {
    await RunWithClockAsync((Task)call);
    return await call;
  }

  private async Task RunWithClockAsync(Task call)
  {
    for (int i = 0; i < 600 && !call.IsCompleted; i++)
    {
      for (int j = 0; j < 20 && !call.IsCompleted; j++)
      {
        await Task.Yield();
      }

      _time.Advance(TimeSpan.FromSeconds(1));
    }

    Assert.True(call.IsCompleted, "The call did not finish within 10 minutes of fake time.");
    await call;
  }

  // Answers each attempt with the next status code (the last one repeats), or hangs until cancelled.
  private sealed class ScriptedHandler(FakeTimeProvider clock) : HttpMessageHandler
  {
    private readonly Queue<HttpStatusCode> _answers = new();
    private HttpStatusCode _last = HttpStatusCode.OK;

    public bool Hang { get; set; }

    public List<HttpMethod> Attempts { get; } = [];

    public List<TimeSpan> CancelledAfter { get; } = [];

    public void Answer(params HttpStatusCode[] statusCodes)
    {
      foreach (HttpStatusCode statusCode in statusCodes)
      {
        _answers.Enqueue(statusCode);
      }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
      Attempts.Add(request.Method);
      if (Hang)
      {
        DateTimeOffset started = clock.GetUtcNow();
        // Continues inside the fake clock's Advance, so the retry's delay starts at the fake time of the cut-off.
        TaskCompletionSource cancelled = new();
        using (cancellationToken.Register(() => cancelled.TrySetResult()))
        {
          await cancelled.Task;
        }

        CancelledAfter.Add(clock.GetUtcNow() - started);
        cancellationToken.ThrowIfCancellationRequested();
      }

      HttpStatusCode statusCode = _answers.Count > 0 ? _answers.Dequeue() : _last;
      _last = statusCode;
      return new HttpResponseMessage(statusCode) { RequestMessage = request };
    }
  }
}