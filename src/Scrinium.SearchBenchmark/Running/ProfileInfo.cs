using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Running;

/// <summary>A profile's generated users.</summary>
/// <param name="Profile">The profile.</param>
/// <param name="Users">How many generated users fall in it.</param>
/// <param name="MinShare">The smallest share of bundles one of them may see.</param>
/// <param name="MeanShare">The mean share.</param>
/// <param name="MaxShare">The largest share.</param>
public sealed record ProfileInfo(UserProfile Profile, int Users, double MinShare, double MeanShare, double MaxShare);