using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>What an accepted upload returns before its file is processed.</summary>
/// <param name="JobId">The ingestion job that processes the upload; its status can be asked for.</param>
/// <param name="BundleId">The bundle the upload's sheets will be added to.</param>
/// <param name="DocumentNumber">The bundle's document number.</param>
public sealed record IngestionAccepted(Identity JobId, Identity BundleId, long DocumentNumber);