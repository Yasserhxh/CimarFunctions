using CimarFunctions.Services.Sync;
using Microsoft.Extensions.Logging;

namespace CimarFunctions.Services.PlantBl;

public interface IPlantBlSyncService
{
    Task SyncAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Plant BL reconciliation (Yasser 30/11/2026): for each CimarFlow site, the commandes delivered without SAP BL number are
/// matched against the SAP livraisons of their client (one read per client over the commande date range, same web-api
/// endpoint as the Temara legend sync); the ones SAP shows are closed in the database (BL number, Synchronisee, reprint).
/// Nothing is ever sent to SAP by this service.
/// </summary>
public sealed class PlantBlSyncService : IPlantBlSyncService
{
    private const string LockName = "CimarFlow_Plant_BL_Sync";
    private readonly IPlantBlSyncRepository _repository;
    private readonly IClientLivraisonApi _livraisons;
    private readonly ISyncExecutionLockProvider _lockProvider;
    private readonly ILogger<PlantBlSyncService> _logger;

    public PlantBlSyncService(IPlantBlSyncRepository repository, IClientLivraisonApi livraisons, ISyncExecutionLockProvider lockProvider, ILogger<PlantBlSyncService> logger)
    {
        _repository = repository;
        _livraisons = livraisons;
        _lockProvider = lockProvider;
        _logger = logger;
    }

    public async Task SyncAsync(CancellationToken cancellationToken = default)
    {
        await using var syncLock = await _lockProvider.TryAcquireAsync(LockName, cancellationToken);
        if (!syncLock.Acquired)
        {
            _logger.LogInformation("Plant BL sync skipped because another instance is already running.");
            return;
        }

        var nowUtc = DateTime.UtcNow;
        var since = nowUtc.AddDays(-PlantBlSyncPolicy.DefaultLookbackDays);
        var closed = 0;
        foreach (var schema in PlantBlSyncPolicy.DefaultSchemas)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                closed += await SyncSchemaAsync(schema, since, nowUtc, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // One site must not stop the others; the next run retries.
                _logger.LogError(ex, "Plant BL sync failed for schema {Schema}.", schema);
            }
        }

        _logger.LogInformation("Plant BL sync finished: {Closed} commande(s) closed with their SAP BL.", closed);
    }

    private async Task<int> SyncSchemaAsync(string schema, DateTime sinceUtc, DateTime nowUtc, CancellationToken cancellationToken)
    {
        if (!await _repository.SchemaExistsAsync(schema, cancellationToken))
        {
            _logger.LogInformation("Plant BL sync: schema {Schema} absent, skipped.", schema);
            return 0;
        }

        var candidates = await _repository.GetPendingAsync(schema, sinceUtc, PlantBlSyncPolicy.BatchSizePerSchema, cancellationToken);
        var pending = PlantBlSyncPolicy.SelectBatch(candidates, nowUtc);
        if (pending.Count == 0)
            return 0;
        _logger.LogInformation("Plant BL sync {Schema}: {Count} commande(s) without SAP BL.", schema, pending.Count);

        var closed = 0;
        foreach (var clientGroup in pending.GroupBy(c => PlantBlSyncPolicy.PadClient(c.ClientCode)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var commandes = clientGroup.ToList();
            var (start, end) = PlantBlSyncPolicy.LookupWindow(commandes, nowUtc);
            IReadOnlyList<Models.ExternalLivraisonModel> livraisons;
            try
            {
                livraisons = await _livraisons.GetLivraisonsAsync(clientGroup.Key, start, end, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // SAP/web-api slow or down for this client: left for the next run, nothing written.
                _logger.LogWarning(ex, "Plant BL sync {Schema}: SAP livraison lookup failed for client {Client} ({Count} commande(s)).", schema, clientGroup.Key, commandes.Count);
                continue;
            }

            var lookup = $"api/Client/Livraisons customerNumber={clientGroup.Key} startDate={start:yyyy-MM-dd} endDate={end:yyyy-MM-dd}";
            foreach (var (commande, numeroBl) in PlantBlSyncPolicy.Match(commandes, livraisons.Select(l => (l.CodeCommandeSap, l.NumeroLivraison))))
            {
                if (await _repository.CloseWithBlAsync(schema, commande.CommandeId, numeroBl, lookup, nowUtc, cancellationToken))
                {
                    closed++;
                    _logger.LogInformation("Plant BL sync {Schema}: commande {CommandeId} ({SalesDocument}) closed with BL {NumeroBl}.", schema, commande.CommandeId, commande.SalesDocument, numeroBl);
                }
            }
        }

        return closed;
    }
}
