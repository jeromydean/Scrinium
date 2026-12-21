namespace Scrinium.SearchBenchmark.Running;

/// <summary>What the benchmark ran on.</summary>
/// <param name="HostOs">The host's operating system.</param>
/// <param name="HostProcessors">The host's logical processors.</param>
/// <param name="SolrVersion">Solr's version.</param>
/// <param name="SolrProcessors">The processors Solr's JVM sees.</param>
/// <param name="SolrMachineMemoryBytes">The memory of the machine Solr runs on.</param>
/// <param name="SolrHeapMaxBytes">Solr's largest heap.</param>
public sealed record MachineInfo(string HostOs, int HostProcessors, string SolrVersion, int SolrProcessors, long SolrMachineMemoryBytes, long SolrHeapMaxBytes);