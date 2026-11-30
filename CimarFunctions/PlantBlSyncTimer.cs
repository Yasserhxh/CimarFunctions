using CimarFunctions.Services.PlantBl;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CimarFunctions;

/// <summary>
/// Every 10 minutes: for the 7 CimarFlow plant sites, reads in SAP the BL of the commandes delivered without SAP BL number and
/// closes them (BL number, Synchronisee, reprint). Read-only on SAP; see <see cref="PlantBlSyncService"/>.
/// </summary>
public sealed class PlantBlSyncTimer
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PlantBlSyncTimer> _logger;

    public PlantBlSyncTimer(IServiceScopeFactory scopeFactory, ILogger<PlantBlSyncTimer> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    [Function(nameof(PlantBlSyncTimer))]
    public async Task Run([TimerTrigger("0 */10 * * * *")] TimerInfo timer, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Plant BL sync timer fired at {Now}. Next={NextRun}", DateTime.UtcNow, timer.ScheduleStatus?.Next);
        try
        {
            using var scope = _scopeFactory.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IPlantBlSyncService>().SyncAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogInformation("Plant BL sync timer cancelled.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled plant BL sync timer error.");
            throw;
        }
    }
}
