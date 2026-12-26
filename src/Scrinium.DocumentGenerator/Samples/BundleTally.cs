namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// Counts the finished bundles of a seeding run. A bundle is finished once every source file of its group is ready;
/// one with a failed file never is. The files of a group are started one after another, before those of the next group.
/// </summary>
public sealed class BundleTally
{
  private readonly Dictionary<int, int> _unready = [];
  private int _started;
  private int? _lastGroup;

  /// <summary>Records that a source file of <paramref name="group"/> is being uploaded.</summary>
  /// <param name="group">The file's group, which becomes one bundle.</param>
  public void FileStarted(int group)
  {
    if (_lastGroup != group)
    {
      _lastGroup = group;
      _started++;
    }

    _unready[group] = _unready.GetValueOrDefault(group) + 1;
  }

  /// <summary>Records that a started source file of <paramref name="group"/> finished processing.</summary>
  /// <param name="group">The file's group.</param>
  /// <exception cref="ArgumentException">The group has no started file that is still open.</exception>
  public void FileReady(int group)
  {
    if (!_unready.TryGetValue(group, out int open))
    {
      throw new ArgumentException("The group has no open source file.", nameof(group));
    }

    if (open == 1)
    {
      _unready.Remove(group);
    }
    else
    {
      _unready[group] = open - 1;
    }
  }

  /// <summary>Returns how many bundles are finished.</summary>
  /// <param name="allStarted">
  /// Every file of the run was started. Until then the last group may get more files, so it isn't counted yet.
  /// </param>
  public int Finished(bool allStarted)
  {
    bool lastMayGrow = !allStarted && _lastGroup is { } last && !_unready.ContainsKey(last);
    return _started - _unready.Count - (lastMayGrow ? 1 : 0);
  }
}