namespace Scrinium.Client.Api.Health;

/// <summary>The jobs at one stage (ADMIN-1).</summary>
/// <param name="Stage">The stage, e.g. <c>split</c>.</param>
/// <param name="Waiting">Due and not held.</param>
/// <param name="Running">Held by a processing worker.</param>
/// <param name="BackingOff">Not due yet.</param>
public sealed record StageBacklog(string Stage, int Waiting, int Running, int BackingOff);