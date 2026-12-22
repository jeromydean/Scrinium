namespace Scrinium.SearchBenchmark.Indexing;

/// <summary>Facts about the search node, from <c>/</c> and <c>_nodes/_local</c>.</summary>
/// <param name="Version">The engine's version.</param>
/// <param name="Processors">The processors the JVM sees.</param>
/// <param name="PhysicalMemoryBytes">The memory of the machine the node runs on (the Podman machine).</param>
/// <param name="HeapUsedBytes">The JVM heap in use now, garbage included.</param>
/// <param name="HeapMaxBytes">The JVM's largest heap.</param>
public sealed record EngineSystemInfo(string Version, int Processors, long PhysicalMemoryBytes, long HeapUsedBytes, long HeapMaxBytes);