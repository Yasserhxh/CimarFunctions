using Xunit;

namespace CimarFunctions.Tests;

public class DashboardOverviewQueryTests
{
    // The Loading Board polls every 10 s: only trucks still in the plant (steps 1-4) are shown, never the ~26 000 finished ones (01/12/2026).
    [Fact]
    public void OverviewSql_OnlyLegendsStillInThePlant()
    {
        Assert.Contains("WHERE L.Step BETWEEN 1 AND 4", CimarFunctions.Services.Dashboard.DashboardOverviewQuery.Sql);
    }
}
