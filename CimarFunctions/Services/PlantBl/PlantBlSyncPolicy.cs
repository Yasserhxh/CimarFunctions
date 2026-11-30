namespace CimarFunctions.Services.PlantBl;

/// <summary>
/// A commande of a plant site (CimarFlow offline expedition) delivered but whose BL has no SAP number yet.
/// Statut Livree | ErreurSync (BL issued), SalesDocument known (SAP order created), BonsDeLivraison.NumeroSap NULL.
/// </summary>
public sealed record PlantPendingBl(
    string Schema,
    int CommandeId,
    string SalesDocument,
    string ClientCode,
    DateTime CreatedAtUtc);

/// <summary>
/// Pure rules of the plant BL reconciliation timer (Yasser 30/11/2026): read-only on SAP (livraison list of the client over the
/// commande date range, same lookup as Temara), then DB-only closing of the commande when SAP shows the BL.
/// </summary>
public static class PlantBlSyncPolicy
{
    /// <summary>Plant schemas of the DSS database served by the 7 CimarFlow sites.</summary>
    public static readonly IReadOnlyList<string> DefaultSchemas =
        ["Marrakech", "Safi", "Jorf", "Cimsud", "Nador", "Indusaha", "AitBaha"];

    /// <summary>Only commandes created in the last N days are reconciled (older ones are the guichet's call).</summary>
    public const int DefaultLookbackDays = 30;

    public const int BatchSizePerSchema = 200;

    /// <summary>SAP pads customer codes to 10 digits (sold-to).</summary>
    public static string PadClient(string code) => (code ?? string.Empty).Trim().PadLeft(10, '0');

    /// <summary>SAP livraison lookup window for a group of commandes: creation − 1 day → today + 1 day (rule of 30/11/2026).</summary>
    public static (DateTime Start, DateTime End) LookupWindow(IEnumerable<PlantPendingBl> commandes, DateTime nowUtc)
    {
        var earliest = commandes.Select(c => c.CreatedAtUtc.Date).DefaultIfEmpty(nowUtc.Date).Min();
        return (earliest.AddDays(-1), nowUtc.Date.AddDays(1));
    }

    /// <summary>Keeps the pending commandes still inside the lookback window, oldest first.</summary>
    public static IReadOnlyList<PlantPendingBl> SelectBatch(IEnumerable<PlantPendingBl> candidates, DateTime nowUtc, int lookbackDays = DefaultLookbackDays, int batchSize = BatchSizePerSchema)
    {
        var since = nowUtc.AddDays(-lookbackDays);
        return candidates
            .Where(c => c.CreatedAtUtc >= since && !string.IsNullOrWhiteSpace(c.SalesDocument) && !string.IsNullOrWhiteSpace(c.ClientCode))
            .OrderBy(c => c.CreatedAtUtc)
            .Take(batchSize)
            .ToList();
    }

    /// <summary>
    /// Matches the SAP livraisons of a client to the pending commandes by transport code (the SAP order number, zero-padding
    /// tolerant). One BL per commande; a livraison without a known commande is ignored.
    /// </summary>
    public static IReadOnlyList<(PlantPendingBl Commande, string NumeroBl)> Match(
        IEnumerable<PlantPendingBl> commandes,
        IEnumerable<(string CodeCommandeSap, string NumeroLivraison)> livraisons)
    {
        var parCode = livraisons
            .Where(l => !string.IsNullOrWhiteSpace(l.CodeCommandeSap) && !string.IsNullOrWhiteSpace(l.NumeroLivraison))
            .GroupBy(l => NormaliserCode(l.CodeCommandeSap))
            .ToDictionary(g => g.Key, g => g.First().NumeroLivraison.Trim());
        var result = new List<(PlantPendingBl, string)>();
        foreach (var commande in commandes)
        {
            if (parCode.TryGetValue(NormaliserCode(commande.SalesDocument), out var numero))
                result.Add((commande, numero));
        }
        return result;
    }

    private static string NormaliserCode(string code) => (code ?? string.Empty).Trim().TrimStart('0');
}
