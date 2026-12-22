namespace Scrinium.Desktop.LiveCheck;

/// <summary>One running process and the process that started it.</summary>
/// <param name="Id">The process id.</param>
/// <param name="ParentId">The parent's process id.</param>
public readonly record struct ProcessLink(int Id, int ParentId);