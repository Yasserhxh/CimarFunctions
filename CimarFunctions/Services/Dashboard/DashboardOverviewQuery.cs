namespace CimarFunctions.Services.Dashboard;

/// <summary>Query of the Loading Board (DashboardOverview, polled every 10 s by each open screen).</summary>
public static class DashboardOverviewQuery
{
    public const string Sql = @"
        SELECT
            L.Id,
            L.ClientName,
            L.Matricule,
            L.Produit1,
            L.Quantite1,
            L.Produit2,
            L.Quantite2,
            L.TypeProduit,
            L.Step,

            ElapsedTime =
                ISNULL(
                    CASE 
                        WHEN Step = 1 THEN DATEDIFF(
                                MINUTE, 
                                ParkingAt, 
                                CONVERT(datetime, SYSDATETIMEOFFSET() AT TIME ZONE 'Morocco Standard Time')
                            )
                        WHEN Step = 2 THEN DATEDIFF(
                                MINUTE, 
                                PabEntryAt, 
                                CONVERT(datetime, SYSDATETIMEOFFSET() AT TIME ZONE 'Morocco Standard Time')
                            )
                        WHEN Step = 3 THEN DATEDIFF(
                                MINUTE, 
                                StartChargingAt, 
                                CONVERT(datetime, SYSDATETIMEOFFSET() AT TIME ZONE 'Morocco Standard Time')
                            )
                        WHEN Step = 4 THEN DATEDIFF(
                                MINUTE, 
                                FinishedChargingAt, 
                                CONVERT(datetime, SYSDATETIMEOFFSET() AT TIME ZONE 'Morocco Standard Time')
                            )
                    END,
                0),

            StatusColor =
                CASE 
                    WHEN Step = 1 THEN 'Red'      -- Parking
                    WHEN Step = 2 THEN 'Red'      -- Usine Step 2
                    WHEN Step = 3 THEN 'Yellow'   -- Chargement
                    WHEN Step = 4 THEN 'Green'    -- Usine Step 4
                    ELSE 'NA'
                END,

            Produit1Type =
                (SELECT TOP 1 Type FROM dbo.EcareCiments WHERE Name = L.Produit1)

        FROM dbo.Ecare_Order_Legend L
        WHERE L.Step BETWEEN 1 AND 4
        ORDER BY L.CreatedAt DESC;
        ";
}
