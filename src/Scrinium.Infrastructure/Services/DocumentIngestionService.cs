using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Infrastructure.Services;

public class DocumentIngestionService : IDocumentIngestionService
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IStorageService _storageService;
  private readonly IBundleRepository _bundleRepository;
  private readonly ISheetRepository _sheetRepository;
  private readonly IOutboxRepository _outboxRepository;

  public DocumentIngestionService(
      ScriniumDbContext dbContext,
      IStorageService storageService,
      IBundleRepository bundleRepository,
      ISheetRepository sheetRepository,
      IOutboxRepository outboxRepository)
  {
    _dbContext = dbContext;
    _storageService = storageService;
    _bundleRepository = bundleRepository;
    _sheetRepository = sheetRepository;
    _outboxRepository = outboxRepository;
  }

  public Task<Identity> IngestDocumentAsync(Stream fileStream, string fileName, Identity bundleId, CancellationToken ct = default)
  {
    throw new NotImplementedException();
  }
}