using System.Globalization;
using System.Net;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// Has the search index rebuilt after upload dates were changed in the database, and waits until that is done. The
/// index learns of the changes no other way, because no outbox event tells it.
/// </summary>
internal sealed class SeedIndexRebuild
{
  /// <summary>How often a rebuild is asked about.</summary>
  public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

  private const string IndexPath = "api/admin/search-index";
  private const string RebuildsPath = "api/admin/search-index/rebuilds";

  private static readonly Rebuild Over = new(Guid.Empty, "done", 0, 0, null);

  private readonly SeedAdminApi _api;
  private readonly TimeProvider _time;
  private readonly TextWriter _output;

  /// <summary>Creates the rebuild.</summary>
  public SeedIndexRebuild(SeedAdminApi api, TimeProvider time, TextWriter output)
  {
    ArgumentNullException.ThrowIfNull(api);
    ArgumentNullException.ThrowIfNull(time);
    ArgumentNullException.ThrowIfNull(output);
    _api = api;
    _time = time;
    _output = output;
  }

  /// <summary>Asks for a rebuild and waits for it; one that is already running is waited for first, as it may have read old dates.</summary>
  /// <param name="stallTimeout">How long a rebuild may go without progress.</param>
  /// <param name="cancellationToken">Stops waiting.</param>
  /// <returns>Whether the rebuild was done; what went wrong is printed.</returns>
  public async Task<bool> RunAsync(TimeSpan stallTimeout, CancellationToken cancellationToken)
  {
    while (true)
    {
      Rebuild? mine = null;
      try
      {
        mine = await _api.SendAsync<Rebuild>(HttpMethod.Post, RebuildsPath, new { }, cancellationToken);
      }
      catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.Conflict)
      {
        await _output.WriteLineAsync("Another rebuild of the search index is running; waiting for it before asking for one with the new dates.");
      }
      catch (HttpRequestException exception)
      {
        await _output.WriteLineAsync("The search index could not be rebuilt: " + exception.Message);
        return false;
      }

      if (mine is not null)
      {
        await _output.WriteLineAsync("Rebuilding the search index, so it learns the new upload dates.");
      }

      Rebuild? ended = await WaitAsync(mine?.Id, stallTimeout, cancellationToken);
      if (ended is null)
      {
        await _output.WriteLineAsync("The rebuild of the search index made no progress for " + stallTimeout.ToString("c", CultureInfo.InvariantCulture) + "; stopping. Is the Worker running? Run again to finish.");
        return false;
      }

      if (mine is null)
      {
        continue;
      }

      if (ended.State == "done")
      {
        return true;
      }

      await _output.WriteLineAsync("The rebuild of the search index ended as " + ended.State + ": " + (ended.LastError ?? "no reason given") + ". Run again to finish.");
      return false;
    }
  }

  // Waits for the given rebuild, or for whichever is active when none is given. null when it stalled.
  private async Task<Rebuild?> WaitAsync(Guid? id, TimeSpan stallTimeout, CancellationToken cancellationToken)
  {
    Rebuild? last = null;
    DateTimeOffset lastProgress = _time.GetUtcNow();
    DateTimeOffset lastReport = lastProgress;
    while (_time.GetUtcNow() - lastProgress <= stallTimeout)
    {
      Index? index = await IndexAsync(cancellationToken);
      if (index is not null)
      {
        Rebuild? active = index.ActiveRebuild;
        if (active is null || (last is not null && active.Id != last.Id))
        {
          // Somebody else's is over once it isn't the active one; how it ended doesn't matter.
          Rebuild? ended = id is null ? last ?? Over : index.RecentRebuilds.FirstOrDefault(r => r.Id == id);
          if (ended is not null)
          {
            return ended;
          }
        }

        if (active is not null && active != last)
        {
          last = active;
          lastProgress = _time.GetUtcNow();
        }
      }

      if (last is not null && _time.GetUtcNow() - lastReport >= SampleSeeder.ReportInterval)
      {
        lastReport = _time.GetUtcNow();
        await _output.WriteLineAsync("search index: " + last.State + ", " + last.Done.ToString(CultureInfo.InvariantCulture) + "/" + last.Total.ToString(CultureInfo.InvariantCulture) + " sheets");
      }

      await Task.Delay(PollInterval, _time, cancellationToken);
    }

    return null;
  }

  // null when the API or the search cluster doesn't answer; asked again until the stall timeout.
  private async Task<Index?> IndexAsync(CancellationToken cancellationToken)
  {
    try
    {
      return await _api.SendAsync<Index>(HttpMethod.Get, IndexPath, null, cancellationToken);
    }
    catch (HttpRequestException)
    {
      return null;
    }
  }

  private sealed record Rebuild(Guid Id, string State, long Done, long Total, string? LastError);

  private sealed record Index(Rebuild? ActiveRebuild, IReadOnlyList<Rebuild> RecentRebuilds);
}