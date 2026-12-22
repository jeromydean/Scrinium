namespace Scrinium.SearchBenchmark.Running;

/// <summary>What the benchmark ran on.</summary>
/// <param name="HostOs">The host's operating system.</param>
/// <param name="HostProcessors">The host's logical processors.</param>
/// <param name="EngineVersion">The search engine's version.</param>
/// <param name="EngineProcessors">The processors the engine's JVM sees.</param>
/// <param name="EngineMachineMemoryBytes">The memory of the machine the engine runs on.</param>
/// <param name="EngineHeapMaxBytes">The engine's largest heap.</param>
public sealed record MachineInfo(string HostOs, int HostProcessors, string EngineVersion, int EngineProcessors, long EngineMachineMemoryBytes, long EngineHeapMaxBytes);