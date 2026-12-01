namespace CimarFunctions.Services.Sync;

/// <summary>
/// Decides whether a confirmed client order (dbo.Orders) must be flipped to
/// "Livrée" based on its real state in the Ecare expedition flow: an order is
/// delivered once its linked Ecare_Order_Legend has a BonDeLivraison (Step 5).
/// Matching between Orders.NumeroSap and Ecare_Order_Legend.CodeSapCommande is
/// tolerant to SAP leading-zero padding.
/// </summary>
public static class OrderDeliveredSyncPolicy
{
    public const string ConfirmedStatus = "Confirmée";
    public const string DeliveredStatus = "Livrée";

    public static bool ShouldMarkDelivered(string? currentStatut, bool hasBonDeLivraison)
        => hasBonDeLivraison
           && string.Equals(currentStatut?.Trim(), ConfirmedStatus, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Normalizes a SAP sales-document number so "0118006946" and "118006946"
    /// compare equal. Returns null for empty input.
    /// </summary>
    /// <summary>
    /// SAP sales documents as stored in Ecare_Order_Legend.CodeSapCommande (10 digits, zero-padded), plus the plain form for an
    /// unpadded legacy value: a text IN on the column instead of TRY_CONVERT on every row, so the index can be used (01/12/2026).
    /// </summary>
    public static IReadOnlyList<string> SalesDocumentKeys(IEnumerable<long> documents)
    {
        var keys = new List<string>();
        foreach (var document in documents)
        {
            foreach (var key in new[] { document.ToString("D10", System.Globalization.CultureInfo.InvariantCulture), document.ToString(System.Globalization.CultureInfo.InvariantCulture) })
            {
                if (!keys.Contains(key))
                    keys.Add(key);
            }
        }

        return keys;
    }

    public static string? NormalizeSapDoc(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;

        var trimmed = code.Trim().TrimStart('0');
        return trimmed.Length == 0 ? "0" : trimmed;
    }
}
