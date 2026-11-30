using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace CimarFunctions.Services.PlantBl;

public interface IPlantBlSyncRepository
{
    /// <summary>True when the plant schema exists in the database (a site not yet created is skipped, not an error).</summary>
    Task<bool> SchemaExistsAsync(string schema, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlantPendingBl>> GetPendingAsync(string schema, DateTime sinceUtc, int batchSize, CancellationToken cancellationToken);

    /// <summary>
    /// Closes the commande like the plant API's LireBL step: BL number, commande Synchronisee, Livraison/LireBL operations
    /// Synchronisee, archive row, and a BL reprint request for the site's Print.Agent. One transaction; idempotent (NumeroSap guard).
    /// </summary>
    Task<bool> CloseWithBlAsync(string schema, int commandeId, string numeroBl, string lookupDescription, DateTime nowUtc, CancellationToken cancellationToken);
}

public sealed class PlantBlSyncRepository : IPlantBlSyncRepository
{
    private readonly string _connectionString;

    public PlantBlSyncRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("SqlServer")
            ?? throw new InvalidOperationException("ConnectionStrings:SqlServer is not configured.");
    }

    /// <summary>Schema names are a closed list (<see cref="PlantBlSyncPolicy.DefaultSchemas"/>) and still validated before being quoted into SQL.</summary>
    private static string Quoted(string schema)
    {
        if (string.IsNullOrWhiteSpace(schema) || schema.Length > 64 || !schema.All(char.IsLetterOrDigit))
            throw new ArgumentException($"Invalid plant schema name '{schema}'.", nameof(schema));
        return "[" + schema + "]";
    }

    public async Task<bool> SchemaExistsAsync(string schema, CancellationToken cancellationToken)
    {
        _ = Quoted(schema);
        await using var connection = new SqlConnection(_connectionString);
        var found = await connection.ExecuteScalarAsync<int?>(new CommandDefinition(
            "SELECT 1 FROM sys.schemas s WHERE s.name = @Schema AND OBJECT_ID(QUOTENAME(s.name) + N'.[BonsDeLivraison]') IS NOT NULL",
            new { Schema = schema }, cancellationToken: cancellationToken));
        return found == 1;
    }

    public async Task<IReadOnlyList<PlantPendingBl>> GetPendingAsync(string schema, DateTime sinceUtc, int batchSize, CancellationToken cancellationToken)
    {
        var s = Quoted(schema);
        var sql = $@"
SELECT TOP (@BatchSize) @Schema AS Schema_, c.Id AS CommandeId, c.SalesDocument, c.ClientCode, c.CreatedAtUtc
FROM {s}.[Commandes] c
JOIN {s}.[BonsDeLivraison] b ON b.CommandeId = c.Id
WHERE c.Statut IN (N'Livree', N'ErreurSync')
  AND c.SalesDocument IS NOT NULL AND c.SalesDocument <> N''
  AND b.NumeroSap IS NULL
  AND c.CreatedAtUtc >= @SinceUtc
ORDER BY c.CreatedAtUtc";
        await using var connection = new SqlConnection(_connectionString);
        var rows = await connection.QueryAsync<PendingRow>(new CommandDefinition(sql, new { Schema = schema, SinceUtc = sinceUtc, BatchSize = batchSize }, cancellationToken: cancellationToken));
        return rows.Select(r => new PlantPendingBl(r.Schema_, r.CommandeId, r.SalesDocument, r.ClientCode, DateTime.SpecifyKind(r.CreatedAtUtc, DateTimeKind.Utc))).ToList();
    }

    public async Task<bool> CloseWithBlAsync(string schema, int commandeId, string numeroBl, string lookupDescription, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var s = Quoted(schema);
        // Same effects as the plant API's LireBL success (SynchronisationService.LireBlAsync): BL number, commande Synchronisee,
        // the Livraison (if still pending: the livraison exists in SAP) and LireBL operations Synchronisee, an archive row, and a
        // BL reprint for the site's Print.Agent (DemandeePar 'system', picked up by its catch-up polling).
        var sql = $@"
SET XACT_ABORT ON;
BEGIN TRAN;
DECLARE @n int = 0;
UPDATE {s}.[BonsDeLivraison] SET [NumeroSap] = @NumeroBl WHERE [CommandeId] = @CommandeId AND [NumeroSap] IS NULL;
SET @n = @@ROWCOUNT;
IF @n = 1
BEGIN
    UPDATE {s}.[Commandes] SET [Statut] = N'Synchronisee', [UpdatedAtUtc] = @Now
        WHERE [Id] = @CommandeId AND [Statut] IN (N'Livree', N'ErreurSync');
    UPDATE {s}.[SyncOperations] SET [Statut] = N'Synchronisee', [Erreur] = NULL, [VerrouAtUtc] = NULL, [UpdatedAtUtc] = @Now
        WHERE [CommandeId] = @CommandeId AND [Etape] IN (N'Livraison', N'LireBL') AND [Statut] <> N'Synchronisee';
    INSERT INTO {s}.[SapArchives] ([Operation], [RequestXml], [ResponseXml], [Succes], [CorrelationId], [CommandeId], [CreatedAtUtc])
        VALUES (N'LireBL', @Lookup, @Response, 1, N'CimarFunctions.PlantBlSyncTimer', @CommandeId, @Now);
    IF NOT EXISTS (SELECT 1 FROM {s}.[Impressions] WHERE [CommandeId] = @CommandeId AND [Type] = N'BonDeLivraison' AND [Statut] IN (N'EnAttente', N'EnCours'))
        INSERT INTO {s}.[Impressions] ([CommandeId], [Type], [Statut], [Tentatives], [Erreur], [AgentId], [DemandeePar], [CreatedAtUtc], [UpdatedAtUtc], [ImprimeeAtUtc])
            VALUES (@CommandeId, N'BonDeLivraison', N'EnAttente', 0, NULL, NULL, N'system', @Now, @Now, NULL);
END
COMMIT;
SELECT @n;";
        await using var connection = new SqlConnection(_connectionString);
        var updated = await connection.ExecuteScalarAsync<int>(new CommandDefinition(sql, new
        {
            CommandeId = commandeId,
            NumeroBl = numeroBl.Trim(),
            Now = nowUtc,
            Lookup = lookupDescription,
            Response = "{\"numeroBl\":\"" + numeroBl.Trim() + "\",\"source\":\"CimarFunctions.PlantBlSyncTimer\"}",
        }, cancellationToken: cancellationToken));
        return updated == 1;
    }

    private sealed class PendingRow
    {
        public string Schema_ { get; set; } = string.Empty;
        public int CommandeId { get; set; }
        public string SalesDocument { get; set; } = string.Empty;
        public string ClientCode { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; }
    }
}
