using Scrinium.Core.Models;

namespace Scrinium.Core.Interfaces;

/// <summary>Stores the document type list (POC-5); changes write <c>DocumentTypeDefinitionChanged</c> events.</summary>
public interface IDocumentTypeRepository : IListDefinitionRepository<DocumentType>
{
}