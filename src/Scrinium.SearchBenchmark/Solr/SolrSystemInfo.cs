namespace Scrinium.SearchBenchmark.Solr;

/// <summary>Facts from <c>admin/info/system</c>.</summary>
/// <param name="SolrVersion">Solr's version.</param>
/// <param name="Processors">The processors the JVM sees.</param>
/// <param name="PhysicalMemoryBytes">The memory of the machine Solr runs on (the Podman machine).</param>
/// <param name="HeapUsedBytes">The JVM heap in use now, garbage included.</param>
/// <param name="HeapMaxBytes">The JVM's largest heap.</param>
public sealed record SolrSystemInfo(string SolrVersion, int Processors, long PhysicalMemoryBytes, long HeapUsedBytes, long HeapMaxBytes);