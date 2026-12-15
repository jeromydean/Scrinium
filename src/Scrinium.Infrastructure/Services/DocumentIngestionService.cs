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

    public async Task<Identity> IngestDocumentAsync(Stream fileStream, string fileName, Identity bundleId, CancellationToken ct = default)
    {
        // 1. Validation (Simplified: assume valid for now)
        // Real implementation would check MIME type and size here.

        using (Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
        try
        {
            // 2. Ensure Bundle exists
            Bundle? bundle = await _bundleRepository.GetByIdAsync(bundleId, ct);
            if (bundle == null)
            {
                bundle = new Bundle(bundleId, fileName);
                await _bundleRepository.AddAsync(bundle, ct);

                // Outbox: Bundle Created
                await _outboxRepository.AddAsync(new OutboxMessage(
                    Identity.New(),
                    "BundleCreated",
                    $"{{ \"id\": \"{bundle.Id}\", \"name\": \"{bundle.Name}\" }}"
                ), ct);
            }

            // 3. Splitting & Media Generation (Simulated: 1 page)
            int numberOfPages = 1;

            for (int i = 0; i < numberOfPages; i++)
            {
                Identity sheetId = Identity.New();
                int sequenceNumber = i + 1;

                // Upload High-Res asset to SeaweedFS
                fileStream.Position = 0;
                string highResKey = await _storageService.UploadBlobAsync(fileStream, "application/pdf", ct);

                // Create Sheet record
                Sheet sheet = new Sheet(sheetId, bundleId, sequenceNumber, fileStream.Length, bundleId);
                sheet.SetBlobKey(highResKey);

                await _sheetRepository.AddAsync(sheet, ct);

                // Outbox: Sheet Created (to notify Solr)
                await _outboxRepository.AddAsync(new OutboxMessage(
                    Identity.New(),
                    "SheetCreated",
                    $"{{ \"id\": \"{sheet.Id}\", \"bundleId\": \"{sheet.BundleId}\", \"sequenceNumber\": {sheet.SequenceNumber} }}"
                ), ct);
            }

            await transaction.CommitAsync(ct);
        }
        catch (Exception)
        {
            await transaction.RollbackAsync(ct);
            throw;
        }

        return bundleId;
    }
}
