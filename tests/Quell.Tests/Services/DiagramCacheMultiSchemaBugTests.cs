using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.Services;

[Collection("GlobalState")]
public class DiagramCacheMultiSchemaBugTests : IDisposable
{
    private readonly string _key = $"diag_multi_{Guid.NewGuid():N}";

    public DiagramCacheMultiSchemaBugTests() => DiagramCacheService.Instance.ClearAll();
    public void Dispose() => DiagramCacheService.Instance.ClearAll();

    [Fact]
    public void IsStale_MultiSchemaSameTableName_DetectsSchemaChangeAndMatchesFullNames()
    {
        var cache = DiagramCacheService.Instance;
        cache.Store(_key, "MultiSchemaDB", DatabaseType.MSSQL,
        [
            new DiagramTableItem { Schema = "dbo", TableName = "Users" },
            new DiagramTableItem { Schema = "sales", TableName = "Users" }
        ]);

        // Exact same two schema-qualified tables -> not stale
        Assert.False(cache.IsStale(_key, ["dbo.Users", "sales.Users"]));

        // Same bare table name "Users", different schema "hr.Users" -> MUST be stale!
        Assert.True(cache.IsStale(_key, ["dbo.Users", "hr.Users"]));

        // Dropped one of the duplicate-named tables -> MUST be stale!
        Assert.True(cache.IsStale(_key, ["dbo.Users"]));
    }
}
