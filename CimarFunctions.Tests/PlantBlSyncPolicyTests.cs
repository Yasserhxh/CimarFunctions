using System;
using System.Collections.Generic;
using System.Linq;
using CimarFunctions.Services.PlantBl;
using Xunit;

namespace CimarFunctions.Tests;

public class PlantBlSyncPolicyTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 14, 30, 0, DateTimeKind.Utc);

    private static PlantPendingBl Pending(int id, string sales, string client = "1252057", int daysAgo = 2) =>
        new("Marrakech", id, sales, client, Now.AddDays(-daysAgo));

    [Fact]
    public void DefaultSchemas_AreTheSevenSites()
    {
        Assert.Equal(new[] { "Marrakech", "Safi", "Jorf", "Cimsud", "Nador", "Indusaha", "AitBaha" }, PlantBlSyncPolicy.DefaultSchemas);
    }

    [Fact]
    public void PadClient_PadsTo10Digits()
    {
        Assert.Equal("0001252057", PlantBlSyncPolicy.PadClient(" 1252057 "));
        Assert.Equal("0001252057", PlantBlSyncPolicy.PadClient("0001252057"));
    }

    [Fact]
    public void LookupWindow_FromEarliestCreationMinusOneDayToTomorrow()
    {
        var (start, end) = PlantBlSyncPolicy.LookupWindow(new[] { Pending(1, "0118184196", daysAgo: 2), Pending(2, "0118184260", daysAgo: 5) }, Now);

        Assert.Equal(new DateTime(2026, 11, 24), start);
        Assert.Equal(new DateTime(2026, 12, 1), end);
    }

    [Fact]
    public void SelectBatch_DropsOldOrIncompleteRows_OldestFirst()
    {
        var rows = new[]
        {
            Pending(1, "0118184196", daysAgo: 1),
            Pending(2, "0118184260", daysAgo: 40),
            Pending(3, "", daysAgo: 1),
            Pending(4, "0118184231", client: "", daysAgo: 1),
            Pending(5, "0118183300", daysAgo: 3),
        };

        var batch = PlantBlSyncPolicy.SelectBatch(rows, Now);

        Assert.Equal(new[] { 5, 1 }, batch.Select(b => b.CommandeId));
    }

    [Fact]
    public void Match_ByTransportCode_ZeroPaddingTolerant_OneBlPerCommande()
    {
        var commandes = new[] { Pending(1, "0118184196"), Pending(2, "0118184260"), Pending(3, "0118183300") };
        var livraisons = new List<(string, string)>
        {
            ("118184196", "0050847164"),
            ("0118184260", "0050847136"),
            ("0118184260", "0050847999"),
            ("0118189999", "0050840000"),
            ("0118183300", ""),
        };

        var matched = PlantBlSyncPolicy.Match(commandes, livraisons);

        Assert.Equal(2, matched.Count);
        Assert.Equal("0050847164", matched.Single(m => m.Commande.CommandeId == 1).NumeroBl);
        Assert.Equal("0050847136", matched.Single(m => m.Commande.CommandeId == 2).NumeroBl);
    }
}
