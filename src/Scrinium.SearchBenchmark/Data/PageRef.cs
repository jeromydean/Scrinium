namespace Scrinium.SearchBenchmark.Data;

/// <summary>One page of one bundle, both counted from 0.</summary>
public readonly record struct PageRef(int Bundle, int Page);