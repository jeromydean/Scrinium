using Scrinium.Core.Models;

namespace Scrinium.Core.Interfaces;

/// <summary>Stores the tag list (POC-5); changes write <c>TagDefinitionChanged</c> events.</summary>
public interface ITagRepository : IListDefinitionRepository<Tag>
{
}